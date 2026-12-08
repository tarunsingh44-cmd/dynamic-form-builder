using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Domain.Configuration;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Domain.Formulas;
using MySetu.FormEngine.Domain.Rules;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Configuration;

/// <summary>
/// The service behind GET/PUT /api/forms/{id}/definition.
///
/// This is the seam the whole product turns on: everything above it is generic, and
/// everything a business module needs is a row it reads or writes here.
/// </summary>
public sealed class FormStructureService : IFormStructureService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AppDbContext _db;

    public FormStructureService(AppDbContext db) => _db = db;

    // ------------------------------------------------------------------- read

    public async Task<Result<FormDefinitionContractDto>> GetContractAsync(
        Guid formId,
        CancellationToken ct = default)
    {
        FormDefinition? form = await _db.FormDefinitions
            .AsNoTracking()
            .Include(f => f.Module)
            .FirstOrDefaultAsync(f => f.Id == formId, ct);

        return form is null
            ? Result<FormDefinitionContractDto>.Failure(ConfigurationGuards.NotFound("form"))
            : Result.Success(await BuildContractAsync(form, ct));
    }

    public async Task<Result<FormDefinitionContractDto>> GetContractByCodeAsync(
        string moduleCode,
        string formCode,
        CancellationToken ct = default)
    {
        string module = CodeRules.Normalise(moduleCode);
        string code = CodeRules.Normalise(formCode);

        FormDefinition? form = await _db.FormDefinitions
            .AsNoTracking()
            .Include(f => f.Module)
            .FirstOrDefaultAsync(f => f.Code == code && f.Module!.Code == module, ct);

        return form is null
            ? Result<FormDefinitionContractDto>.Failure(ConfigurationGuards.NotFound("form"))
            : Result.Success(await BuildContractAsync(form, ct));
    }

    private async Task<FormDefinitionContractDto> BuildContractAsync(
        FormDefinition form,
        CancellationToken ct)
    {
        List<FormSection> sections = await _db.FormSections
            .AsNoTracking()
            .Where(s => s.FormDefinitionId == form.Id)
            .Include(s => s.Rows)
            .ThenInclude(r => r.Fields)
            .ThenInclude(f => f.Columns)
            .OrderBy(s => s.DisplayOrder)
            .ToListAsync(ct);

        // Every master referenced anywhere on the form — INCLUDING inside tables —
        // fetched in ONE query rather than one per dropdown. A form with eight
        // dropdowns onto the same Department list must not become eight round trips,
        // and a table column that reads from a master is the easiest one to forget.
        HashSet<string> masterCodes = sections
            .SelectMany(s => s.Rows)
            .SelectMany(r => r.Fields)
            .SelectMany(f => f.Columns.Append(f))
            .Where(f => !string.IsNullOrWhiteSpace(f.MasterCode))
            .Select(f => f.MasterCode!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Dictionary<string, List<LookupOptionDto>> optionsByMaster = await LoadOptionsAsync(masterCodes, ct);

        // Phase 10 — role names for User fields limited to a role, in one query.
        Guid[] roleIds = sections
            .SelectMany(s => s.Rows)
            .SelectMany(r => r.Fields)
            .SelectMany(f => f.Columns.Append(f))
            .Where(f => f.UserRoleId.HasValue)
            .Select(f => f.UserRoleId!.Value)
            .Distinct()
            .ToArray();

        Dictionary<Guid, string> roleNames = roleIds.Length == 0
            ? []
            : await _db.Roles
                .AsNoTracking()
                .Where(r => roleIds.Contains(r.Id))
                .ToDictionaryAsync(r => r.Id, r => r.Name ?? string.Empty, ct);

        FormDefinitionContractDto contract = new()
        {
            Id = form.Id,
            ModuleId = form.ModuleId,
            ModuleCode = form.Module?.Code ?? string.Empty,
            ModuleName = form.Module?.Name ?? string.Empty,
            Code = form.Code,
            Name = form.Name,
            Description = form.Description,
            Instructions = form.Instructions,
            Status = form.Status,
            IsActive = form.IsActive,
            CanEditStructure = FormLifecycleRules.CanEditStructure(form.Status),
            CanAcceptSubmissions = FormLifecycleRules.CanAcceptSubmissions(form.Status, form.IsActive),
            ShowSectionsAsTabs = form.ShowSectionsAsTabs,
            Sections = sections.Select(section => new FormSectionDto
            {
                Id = section.Id,
                Code = section.Code,
                Title = section.Title,
                Description = section.Description,
                DisplayOrder = section.DisplayOrder,
                IsCollapsible = section.IsCollapsible,
                IsCollapsedByDefault = section.IsCollapsedByDefault,
                Rows = section.Rows
                    .OrderBy(row => row.DisplayOrder)
                    .Select(row => new FormRowDto
                    {
                        Id = row.Id,
                        DisplayOrder = row.DisplayOrder,
                        Fields = row.Fields
                            .OrderBy(field => field.DisplayOrder)
                            .Select(field => ToFieldDto(field, optionsByMaster, roleNames))
                            .ToList()
                    })
                    .ToList()
            }).ToList()
        };

        // Top-level fields only. A table counts as one field, not as one plus its
        // columns — "10 fields" in the builder header should match what an admin
        // sees on the canvas.
        contract.FieldCount = contract.Sections
            .SelectMany(s => s.Rows)
            .Sum(r => r.Fields.Count);

        List<FormRule> rules = await _db.FormRules
            .AsNoTracking()
            .Where(rule => rule.FormDefinitionId == form.Id)
            .OrderBy(rule => rule.Priority)
            .ThenBy(rule => rule.Code)
            .ToListAsync(ct);

        contract.Rules = rules.Select(rule => new FormRuleDto
        {
            Id = rule.Id,
            Code = rule.Code,
            Name = rule.Name,
            Description = rule.Description,
            Priority = rule.Priority,
            IsActive = rule.IsActive,
            Condition = Deserialise<ConditionGroupDto>(rule.ConditionJson) ?? new ConditionGroupDto(),
            Actions = Deserialise<List<RuleActionDto>>(rule.ActionsJson) ?? []
        }).ToList();

        return contract;
    }

    private async Task<Dictionary<string, List<LookupOptionDto>>> LoadOptionsAsync(
        HashSet<string> masterCodes,
        CancellationToken ct)
    {
        Dictionary<string, List<LookupOptionDto>> result = new(StringComparer.OrdinalIgnoreCase);

        if (masterCodes.Count == 0)
        {
            return result;
        }

        var rows = await _db.Masters
            .AsNoTracking()
            .Where(m => masterCodes.Contains(m.Code) && m.IsActive)
            .Select(m => new
            {
                m.Code,
                Items = m.Items
                    .Where(i => i.IsActive)
                    .OrderBy(i => i.DisplayOrder)
                    .ThenBy(i => i.Label)
                    .Select(i => new { i.Code, i.Label, i.ParentItemId })
                    .ToList()
            })
            .ToListAsync(ct);

        // Phase 10 — a value of a list that hangs off another carries its parent's
        // CODE, which is what a dependent dropdown compares with the answer given.
        // Fetched in one query for every option on the form.
        Guid[] parentIds = rows
            .SelectMany(row => row.Items)
            .Where(i => i.ParentItemId.HasValue)
            .Select(i => i.ParentItemId!.Value)
            .Distinct()
            .ToArray();

        Dictionary<Guid, string> parentCodes = parentIds.Length == 0
            ? []
            : await _db.MasterItems
                .AsNoTracking()
                .Where(i => parentIds.Contains(i.Id))
                .ToDictionaryAsync(i => i.Id, i => i.Code, ct);

        foreach (var row in rows)
        {
            result[row.Code] = row.Items
                .Select(i => new LookupOptionDto
                {
                    Value = i.Code,
                    Label = i.Label,
                    ParentValue = i.ParentItemId is Guid parent ? parentCodes.GetValueOrDefault(parent) : null
                })
                .ToList();
        }

        // A master that has been deactivated or deleted since the form was designed
        // yields an empty list rather than an error: the form still renders, the
        // dropdown is simply empty, and the admin can see why.
        foreach (string code in masterCodes)
        {
            result.TryAdd(code, []);
        }

        return result;
    }

    private static FormFieldDto ToFieldDto(
        FormField field,
        Dictionary<string, List<LookupOptionDto>> optionsByMaster,
        Dictionary<Guid, string> roleNames)
    {
        List<LookupOptionDto> options = [];

        if (!string.IsNullOrWhiteSpace(field.MasterCode))
        {
            options = optionsByMaster.TryGetValue(field.MasterCode, out List<LookupOptionDto>? fromMaster)
                ? fromMaster
                : [];
        }
        else if (!string.IsNullOrWhiteSpace(field.StaticOptionsJson))
        {
            options = Deserialise<List<LookupOptionDto>>(field.StaticOptionsJson) ?? [];
        }

        return new FormFieldDto
        {
            Id = field.Id,
            ComponentType = field.ComponentType,
            FieldName = field.FieldName,
            Label = field.Label,
            Placeholder = field.Placeholder,
            HelpText = field.HelpText,
            DefaultValue = field.DefaultValue,
            IsRequired = field.IsRequired,
            IsReadOnly = field.IsReadOnly,
            IsHidden = field.IsHidden,
            ColumnSpan = field.ColumnSpan,
            DisplayOrder = field.DisplayOrder,
            MasterCode = field.MasterCode,
            Options = options,
            Validation = Deserialise<FieldValidationDto>(field.ValidationJson) ?? new FieldValidationDto(),
            Formula = field.Formula,

            // The client reads IsCalculated rather than re-deriving it from Formula,
            // so a later phase can add another reason a field is computed without
            // every client having to learn about it.
            IsCalculated = !string.IsNullOrWhiteSpace(field.Formula),
            Table = Deserialise<TableConfigDto>(field.TableConfigJson) ?? new TableConfigDto(),

            DependsOn = field.DependsOn,
            UserRoleId = field.UserRoleId,
            UserRoleName = field.UserRoleId is Guid role ? roleNames.GetValueOrDefault(role) : null,

            // One level deep, always: the validator refuses a table inside a table,
            // so this recursion terminates by construction rather than by a guard.
            Columns = field.Columns
                .OrderBy(column => column.DisplayOrder)
                .Select(column => ToFieldDto(column, optionsByMaster, roleNames))
                .ToList()
        };
    }

    private static T? Deserialise<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return default;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            // Malformed configuration must not take a form down. The field renders
            // with its defaults instead.
            return default;
        }
    }

    // ------------------------------------------------------------------ write

    public async Task<Result<FormDefinitionContractDto>> SaveStructureAsync(
        Guid formId,
        SaveFormStructureRequest request,
        CancellationToken ct = default)
    {
        FormDefinition? form = await _db.FormDefinitions
            .Include(f => f.Module)
            .FirstOrDefaultAsync(f => f.Id == formId, ct);

        if (form is null)
        {
            return Result<FormDefinitionContractDto>.Failure(ConfigurationGuards.NotFound("form"));
        }

        // Structure is frozen once published. Submissions mid-approval were filled
        // against these fields, so removing one would orphan their answers.
        if (!FormLifecycleRules.CanEditStructure(form.Status))
        {
            return Result<FormDefinitionContractDto>.Failure(
                "form_published",
                "This form is published. Revert it to draft before changing its fields.",
                ErrorKind.Conflict);
        }

        FormStructureValidator.Outcome outcome = FormStructureValidator.Validate(request);

        if (!outcome.IsValid)
        {
            return Result<FormDefinitionContractDto>.Failure(new AppError(
                "invalid_structure",
                "The form structure has errors.",
                ErrorKind.Validation,
                outcome.Errors));
        }

        // Master codes are checked against the database here rather than in the
        // validator, which stays dependency-free and testable.
        if (outcome.ReferencedMasterCodes.Count > 0)
        {
            List<string> known = await _db.Masters
                .AsNoTracking()
                .Where(m => outcome.ReferencedMasterCodes.Contains(m.Code))
                .Select(m => m.Code)
                .ToListAsync(ct);

            List<string> unknown = outcome.ReferencedMasterCodes
                .Where(code => !known.Contains(code, StringComparer.OrdinalIgnoreCase))
                .ToList();

            if (unknown.Count > 0)
            {
                return Result<FormDefinitionContractDto>.Failure(new AppError(
                    "unknown_master",
                    $"These master lists do not exist: {string.Join(", ", unknown)}.",
                    ErrorKind.Validation,
                    new Dictionary<string, string[]> { ["masterCode"] = unknown.ToArray() }));
            }
        }

        // Phase 10 — a dependent list must really hang off the list of the field it
        // depends on. Otherwise the filter matches nothing, and an operator faces an
        // empty Sub-area dropdown with no idea why.
        if (outcome.Dependencies is { Count: > 0 } dependencies)
        {
            string[] codes = dependencies.Select(d => d.MasterCode).Distinct().ToArray();

            var lists = await _db.Masters
                .AsNoTracking()
                .Where(m => codes.Contains(m.Code))
                .Select(m => new
                {
                    m.Code,
                    ParentCode = _db.Masters.Where(p => p.Id == m.ParentMasterId).Select(p => p.Code).FirstOrDefault()
                })
                .ToListAsync(ct);

            Dictionary<string, string[]> dependencyErrors = [];

            foreach (FormStructureValidator.Dependency dependency in dependencies)
            {
                string? actualParent = lists
                    .FirstOrDefault(l => string.Equals(l.Code, dependency.MasterCode, StringComparison.OrdinalIgnoreCase))
                    ?.ParentCode;

                if (!string.Equals(actualParent, dependency.ParentMasterCode, StringComparison.OrdinalIgnoreCase))
                {
                    dependencyErrors[$"{dependency.Key}.dependsOn"] =
                    [
                        actualParent is null
                            ? $"The list '{dependency.MasterCode}' does not hang off another list. Set its parent list to '{dependency.ParentMasterCode}' in Master data first."
                            : $"The list '{dependency.MasterCode}' hangs off '{actualParent}', not '{dependency.ParentMasterCode}'."
                    ];
                }
            }

            if (dependencyErrors.Count > 0)
            {
                return Result<FormDefinitionContractDto>.Failure(new AppError(
                    "invalid_dependency",
                    "A dependent field does not match its master lists.",
                    ErrorKind.Validation,
                    dependencyErrors));
            }
        }

        // Phase 10 — a User field limited to a role needs a role that exists.
        if (outcome.ReferencedRoleIds is { Count: > 0 } roleIds)
        {
            int known = await _db.Roles.AsNoTracking().CountAsync(r => roleIds.Contains(r.Id), ct);

            if (known != roleIds.Count)
            {
                return Result<FormDefinitionContractDto>.Failure(new AppError(
                    "unknown_role",
                    "A User field is limited to a role that does not exist.",
                    ErrorKind.Validation,
                    new Dictionary<string, string[]> { ["userRoleId"] = ["That role was not found."] }));
            }
        }

        // Npgsql is registered with EnableRetryOnFailure, and a retrying execution
        // strategy refuses a hand-rolled transaction: if the connection drops
        // mid-transaction EF cannot know how much of it committed, so it will not
        // silently replay it. The whole unit is handed to the strategy instead, so a
        // retry re-runs it from the beginning.
        var strategy = _db.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            // A retry re-enters this delegate with whatever the failed attempt left
            // in the change tracker. Clearing it first is what makes the second run
            // identical to the first rather than a duplicate of it. Nothing loaded
            // earlier in this method is needed past this point — only formId is.
            _db.ChangeTracker.Clear();

            await using var transaction = await _db.Database.BeginTransactionAsync(ct);

            // Replace, do not merge. These rows carry no soft delete precisely so
            // this is a clean sweep; nothing references them by id.
            //
            // Columns are loaded too. The database would cascade them anyway, but EF
            // needs them tracked to issue the deletes in an order the foreign keys
            // accept — an untracked column left behind becomes an orphan the check
            // constraint then refuses on the next save.
            List<FormSection> existing = await _db.FormSections
                .Where(s => s.FormDefinitionId == formId)
                .Include(s => s.Rows)
                .ThenInclude(r => r.Fields)
                .ThenInclude(f => f.Columns)
                .ToListAsync(ct);

            _db.FormSections.RemoveRange(existing);
            await _db.SaveChangesAsync(ct);

            foreach (SaveSectionRequest sectionRequest in request.Sections.OrderBy(s => s.DisplayOrder))
            {
                FormSection section = new()
                {
                    FormDefinitionId = formId,
                    Code = CodeRules.Normalise(sectionRequest.Code),
                    Title = sectionRequest.Title.Trim(),
                    Description = Trim(sectionRequest.Description),
                    DisplayOrder = sectionRequest.DisplayOrder,
                    IsCollapsible = sectionRequest.IsCollapsible,
                    IsCollapsedByDefault = sectionRequest.IsCollapsible && sectionRequest.IsCollapsedByDefault
                };

                _db.FormSections.Add(section);

                foreach (SaveRowRequest rowRequest in sectionRequest.Rows.OrderBy(r => r.DisplayOrder))
                {
                    FormRow row = new()
                    {
                        FormSectionId = section.Id,
                        DisplayOrder = rowRequest.DisplayOrder
                    };

                    _db.FormRows.Add(row);

                    foreach (SaveFieldRequest fieldRequest in rowRequest.Fields.OrderBy(f => f.DisplayOrder))
                    {
                        FormField field = ToEntity(fieldRequest, formId, rowId: row.Id, parentFieldId: null);
                        _db.FormFields.Add(field);

                        // A table's columns, written as fields of their own. Ordered
                        // by index rather than by the client's DisplayOrder, because
                        // the builder sends columns in the order they are drawn and
                        // that IS the column order.
                        if (fieldRequest.ComponentType == ComponentType.Table)
                        {
                            int columnOrder = 0;

                            foreach (SaveFieldRequest columnRequest in fieldRequest.Columns)
                            {
                                FormField column = ToEntity(
                                    columnRequest,
                                    formId,
                                    rowId: null,
                                    parentFieldId: field.Id);

                                column.DisplayOrder = columnOrder++;
                                _db.FormFields.Add(column);
                            }
                        }
                    }
                }
            }

            // Rules are replaced wholesale alongside the structure, in the SAME
            // transaction. A form is never briefly saved with new fields and old
            // rules pointing at names that no longer exist.
            List<FormRule> existingRules = await _db.FormRules
                .Where(rule => rule.FormDefinitionId == formId)
                .ToListAsync(ct);

            _db.FormRules.RemoveRange(existingRules);

            int rulePriority = 0;

            foreach (SaveRuleRequest ruleRequest in request.Rules)
            {
                _db.FormRules.Add(new FormRule
                {
                    FormDefinitionId = formId,
                    Code = CodeRules.Normalise(ruleRequest.Code),
                    Name = ruleRequest.Name.Trim(),
                    Description = Trim(ruleRequest.Description),
                    Priority = rulePriority++,
                    IsActive = ruleRequest.IsActive,
                    ConditionJson = JsonSerializer.Serialize(ruleRequest.Condition, Json),
                    ActionsJson = JsonSerializer.Serialize(ruleRequest.Actions, Json)
                });
            }

            // Phase 9 — the one form-level display setting that travels with the
            // structure. Loaded again here because the tracker was cleared at the top
            // of this attempt; the copy loaded before it is no longer tracked.
            if (request.ShowSectionsAsTabs is bool tabs)
            {
                FormDefinition header = await _db.FormDefinitions.FirstAsync(f => f.Id == formId, ct);
                header.ShowSectionsAsTabs = tabs;
            }

            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        });

        return await GetContractAsync(formId, ct);
    }

    private static FormField ToEntity(
        SaveFieldRequest request,
        Guid formId,
        Guid? rowId,
        Guid? parentFieldId)
    {
        bool takesOptions = ComponentTypeTraits.NeedsOptions(request.ComponentType);

        string? masterCode = takesOptions && !string.IsNullOrWhiteSpace(request.MasterCode)
            ? CodeRules.Normalise(request.MasterCode)
            : null;

        string? staticOptions = takesOptions && masterCode is null && request.StaticOptions.Count > 0
            ? JsonSerializer.Serialize(request.StaticOptions, Json)
            : null;

        // Stored only where it means something, so a NULL in this column reads as
        // "not a table and not inside one" rather than "defaults, probably".
        bool carriesTableConfig =
            request.ComponentType == ComponentType.Table || parentFieldId is not null;

        string? tableConfig = carriesTableConfig
            ? JsonSerializer.Serialize(request.Table, Json)
            : null;

        return new FormField
        {
            FormDefinitionId = formId,
            FormRowId = rowId,
            ParentFieldId = parentFieldId,
            ComponentType = request.ComponentType,
            FieldName = FieldNameRules.Normalise(request.FieldName),
            Label = request.Label.Trim(),
            Placeholder = Trim(request.Placeholder),
            HelpText = Trim(request.HelpText),
            DefaultValue = Trim(request.DefaultValue),
            IsRequired = request.IsRequired,
            IsReadOnly = request.IsReadOnly,
            IsHidden = request.IsHidden,
            ColumnSpan = request.ColumnSpan,
            DisplayOrder = request.DisplayOrder,
            MasterCode = masterCode,
            StaticOptionsJson = staticOptions,
            ValidationJson = JsonSerializer.Serialize(request.Validation, Json),
            TableConfigJson = tableConfig,

            // Only numeric fields can carry one; the validator has already refused
            // anything else, so a stray formula never reaches the column.
            Formula = string.IsNullOrWhiteSpace(request.Formula) ? null : request.Formula.Trim(),

            // Phase 10 — each only where it means something; the validator has refused
            // the rest.
            DependsOn = masterCode is not null && !string.IsNullOrWhiteSpace(request.DependsOn)
                ? FieldNameRules.Normalise(request.DependsOn)
                : null,
            UserRoleId = request.ComponentType == ComponentType.User ? request.UserRoleId : null
        };
    }

    private static string? Trim(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ------------------------------------------------------------- evaluation

    public async Task<Result<EvaluateResponseDto>> EvaluateAsync(
        Guid formId,
        EvaluateRequest request,
        CancellationToken ct = default)
    {
        Result<FormDefinitionContractDto> contract = await GetContractAsync(formId, ct);

        if (contract.Failed)
        {
            return Result<EvaluateResponseDto>.Failure(contract.Error!);
        }

        // Pure from here: the evaluator gets the definition and the answers and
        // nothing else, which is what lets Phase 7 call the identical code path at
        // submit and the smoke checks exercise it with no database at all.
        return Result.Success(FormEvaluator.Evaluate(contract.Value!, request.Answers));
    }
}