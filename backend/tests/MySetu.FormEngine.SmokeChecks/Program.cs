using System.ComponentModel.DataAnnotations;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Common.Errors;
using MySetu.FormEngine.Application.Security;
using MySetu.FormEngine.Domain.Common;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Domain.Formulas;
using MySetu.FormEngine.Domain.Rules;
using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Configuration.Dtos;
using MySetu.FormEngine.Infrastructure.Persistence.Conventions;
using MySetu.FormEngine.Infrastructure.Persistence;
using MySetu.FormEngine.Infrastructure.Setup;
using MySetu.FormEngine.Application.Submissions;
using MySetu.FormEngine.Application.Workflow;
using MySetu.FormEngine.Application.Workflow.Dtos;

int failures = 0;

void Check(string name, bool condition, string? detail = null)
{
    if (condition)
    {
        Console.WriteLine($"PASS  {name}");
        return;
    }

    failures++;
    Console.WriteLine($"FAIL  {name}{(detail is null ? "" : $"  -> {detail}")}");
}

// ---------------------------------------------------------------------------
// 1. snake_case naming: this drives every column name in the schema.
// ---------------------------------------------------------------------------
(string Input, string Expected)[] namingCases =
[
    ("Id", "id"),
    ("IsDeleted", "is_deleted"),
    ("CreatedAtUtc", "created_at_utc"),
    ("AspNetUsers", "asp_net_users"),
    ("NormalizedUserName", "normalized_user_name"),
    ("MustChangePassword", "must_change_password"),
    ("ReplacedByToken", "replaced_by_token"),
    ("EmployeeCode", "employee_code"),
    ("ManagerId", "manager_id"),
    ("UserNameIndex", "user_name_index"),
    ("PK_RefreshTokens", "pk_refresh_tokens"),
    ("FK_RefreshTokens_AppUsers_UserId", "fk_refresh_tokens_app_users_user_id"),
    ("IX_AppUsers_ManagerId", "ix_app_users_manager_id"),
    ("__EFMigrationsHistory", "__ef_migrations_history"),
    ("JSONBData", "jsonb_data"),
    ("Address2Line", "address2_line"),
    ("already_snake", "already_snake"),
    ("", ""),
];

foreach ((string input, string expected) in namingCases)
{
    string actual = SnakeCaseNamer.ToSnakeCase(input);
    Check($"snake_case \"{input}\" -> \"{expected}\"", actual == expected, $"got \"{actual}\"");
}

// ---------------------------------------------------------------------------
// 2. Result: success/failure carry the right payload and error kind.
// ---------------------------------------------------------------------------
Result<int> ok = Result.Success(42);
Check("Result success has value", ok.Succeeded && ok.Value == 42 && ok.Error is null);

Result<int> notFound = Result<int>.Failure("not_found", "gone", ErrorKind.NotFound);
Check("Result failure keeps kind",
    notFound.Failed && notFound.Value == 0 && notFound.Error!.Kind == ErrorKind.NotFound);

Result plain = Result.Failure("conflict", "clash", ErrorKind.Conflict);
Check("Non-generic failure keeps code", plain.Failed && plain.Error!.Code == "conflict");

AppError withFields = new(
    "validation_failed",
    "bad",
    ErrorKind.Validation,
    new Dictionary<string, string[]> { ["userName"] = ["required"] });

Check("AppError carries field errors", withFields.FieldErrors!["userName"][0] == "required");

// ---------------------------------------------------------------------------
// 3. PagedRequest clamping: a hostile page size cannot blow up a query.
// ---------------------------------------------------------------------------
PagedRequest paging = new() { Page = 3, PageSize = 50 };
Check("Skip is computed from page/size", paging.Skip == 100, $"got {paging.Skip}");

paging.PageSize = 100_000;
Check("PageSize clamps to the 200 maximum", paging.PageSize == 200, $"got {paging.PageSize}");

paging.PageSize = 0;
Check("PageSize clamps to a 1 minimum", paging.PageSize == 1, $"got {paging.PageSize}");

PagedResult<string> page = new(["a", "b", "c"], totalCount: 25, page: 2, pageSize: 10);
Check("PagedResult paging maths",
    page.TotalPages == 3 && page.HasNext && page.HasPrevious,
    $"pages={page.TotalPages} next={page.HasNext} prev={page.HasPrevious}");

PagedResult<string> lastPage = new([], totalCount: 0, page: 1, pageSize: 10);
Check("Empty PagedResult has no pages and no next",
    lastPage.TotalPages == 0 && !lastPage.HasNext && !lastPage.HasPrevious);

// ---------------------------------------------------------------------------
// 4. DataAnnotations on the auth DTOs actually reject bad input.
// ---------------------------------------------------------------------------
MySetu.FormEngine.Application.Auth.Dtos.LoginRequest emptyLogin = new();
List<ValidationResult> results = [];
bool emptyIsValid = Validator.TryValidateObject(
    emptyLogin, new ValidationContext(emptyLogin), results, validateAllProperties: true);

Check("Empty login fails validation on both fields",
    !emptyIsValid && results.Count == 2,
    $"valid={emptyIsValid} errors={results.Count}");

MySetu.FormEngine.Application.Auth.Dtos.ChangePasswordRequest shortPassword = new()
{
    CurrentPassword = "whatever",
    NewPassword = "short"
};

results.Clear();
bool shortIsValid = Validator.TryValidateObject(
    shortPassword, new ValidationContext(shortPassword), results, validateAllProperties: true);

Check("New password shorter than 8 characters is rejected", !shortIsValid);

// ---------------------------------------------------------------------------
// 5. Permission seed map is internally consistent.
// ---------------------------------------------------------------------------
Check("Permissions.All has no duplicates",
    Permissions.All.Length == Permissions.All.Distinct().Count());

Check("Administrator is granted every permission",
    Permissions.DefaultRoleGrants[AppRoles.Administrator].Length == Permissions.All.Length);

bool grantsAreKnown = Permissions.DefaultRoleGrants
    .SelectMany(pair => pair.Value)
    .All(permission => Permissions.All.Contains(permission));

Check("Every seeded grant is a declared permission", grantsAreKnown);

bool rolesAreSeeded = Permissions.DefaultRoleGrants.Keys.All(role => AppRoles.Seeded.Contains(role));
Check("Every role in the grant map is a seeded role", rolesAreSeeded);

Check("Employee cannot approve",
    !Permissions.DefaultRoleGrants[AppRoles.Employee].Contains(Permissions.SubmissionApprove));

Check("Employee cannot write configuration",
    !Permissions.DefaultRoleGrants[AppRoles.Employee].Contains(Permissions.FormWrite));

// Phase 9 — the role editor draws its checkboxes from this catalogue, so a
// permission missing from it is one no administrator could ever grant.
Check("Every permission appears in the role editor's catalogue exactly once",
    Permissions.All.All(p => PermissionCatalog.All.Count(c => c.Code == p) == 1));

Check("The catalogue lists no permission the engine does not know",
    PermissionCatalog.All.All(c => Permissions.All.Contains(c.Code)));

Check("Every catalogue entry has a label and a description",
    PermissionCatalog.All.All(c => c.Label.Length > 0 && c.Description.Length > 0 && c.Group.Length > 0));

// The claim type used when issuing a token and the one policies require must be
// the same string, or every permission policy silently denies.
Check("Permission claim type matches the JWT claim name",
    Permissions.ClaimType == JwtClaimNames.Permission,
    $"'{Permissions.ClaimType}' vs '{JwtClaimNames.Permission}'");

Check("JWT claim names are the short forms, not WS-* URIs",
    JwtClaimNames.Role == "role" &&
    JwtClaimNames.Name == "name" &&
    JwtClaimNames.Subject == "sub" &&
    !JwtClaimNames.Role.Contains("://"));

Check("Manager can approve and read all submissions",
    Permissions.DefaultRoleGrants[AppRoles.Manager].Contains(Permissions.SubmissionApprove) &&
    Permissions.DefaultRoleGrants[AppRoles.Manager].Contains(Permissions.SubmissionReadAll));

// ---------------------------------------------------------------------------
// 6. Auditing contracts are implemented by the shared base class.
// ---------------------------------------------------------------------------
TestEntity entity = new();
Check("AuditableEntity assigns an Id on construction", entity.Id != Guid.Empty);
Check("AuditableEntity implements IAuditable", entity is IAuditable);
Check("AuditableEntity implements ISoftDeletable", entity is ISoftDeletable);

// ---------------------------------------------------------------------------
// 7. Exception types map onto the right error kinds.
// ---------------------------------------------------------------------------
Check("NotFoundException maps to NotFound",
    new NotFoundException("Form", "abc").Kind == ErrorKind.NotFound);

Check("ConflictException maps to Conflict",
    new ConflictException("clash").Kind == ErrorKind.Conflict);

Check("ForbiddenException maps to Forbidden",
    new ForbiddenException().Kind == ErrorKind.Forbidden);

ValidationAppException validation = new(new Dictionary<string, string[]> { ["a"] = ["bad"] });
Check("ValidationAppException carries field errors and kind",
    validation.Kind == ErrorKind.Validation && validation.FieldErrors["a"][0] == "bad");

Check("AppException.ToError preserves code and kind",
    new NotFoundException("Form", 1).ToError() is { Code: "not_found", Kind: ErrorKind.NotFound });

// ---------------------------------------------------------------------------
// 8. Phase 2 — code normalisation. This decides the key that ends up in URLs and,
//    from Phase 3, inside submission data, so it has to be predictable.
// ---------------------------------------------------------------------------
(string Input, string Expected)[] codeCases =
[
    ("incident type", "INCIDENT_TYPE"),
    ("  Safety Monthly Report  ", "SAFETY_MONTHLY_REPORT"),
    ("vehicle-inspection", "VEHICLE_INSPECTION"),
    ("Work   Permit", "WORK_PERMIT"),
    ("already_upper", "ALREADY_UPPER"),
    ("Dept.Admin", "DEPT_ADMIN"),
    ("trailing___", "TRAILING"),
    ("__leading", "LEADING"),
    ("a/b\\c", "A_B_C"),
    ("CAPEX 2026", "CAPEX_2026"),
    ("", ""),
    (null!, ""),
];

foreach ((string input, string expected) in codeCases)
{
    string actual = CodeRules.Normalise(input);
    Check($"code \"{input}\" -> \"{expected}\"", actual == expected, $"got \"{actual}\"");
}

Check("Normalise is idempotent",
    codeCases.All(c => CodeRules.Normalise(CodeRules.Normalise(c.Input)) == c.Expected));

Check("A valid code passes validation", CodeRules.IsValid("VEHICLE_INSPECTION"));
Check("An empty code is rejected", !CodeRules.IsValid(""));
Check("A one-character code is rejected", !CodeRules.IsValid("A"));
Check("A code starting with a digit is rejected", !CodeRules.IsValid("1MODULE"));
Check("A code with a space is rejected", !CodeRules.IsValid("TWO WORDS"));
Check("A code with a hyphen is rejected after normalisation", !CodeRules.IsValid("TWO-WORDS"));
Check("A 51-character code is rejected", !CodeRules.IsValid(new string('A', 51)));
Check("A 50-character code is accepted", CodeRules.IsValid(new string('A', 50)));

Check("Route segment lower-cases and hyphenates",
    CodeRules.ToRouteSegment("SAFETY_MONTHLY_REPORT") == "safety-monthly-report",
    CodeRules.ToRouteSegment("SAFETY_MONTHLY_REPORT"));

// Anything the normaliser produces must survive validation, or an admin could type
// something the UI accepts and the API then rejects.
string[] freeText =
[
    "Safety Monthly Report", "vehicle inspection", "Work Permit Type",
    "Training   Type", "Dept.Admin", "capex related"
];

Check("Everything the normaliser produces from sensible input is valid",
    freeText.All(text => CodeRules.IsValid(CodeRules.Normalise(text))));

// ---------------------------------------------------------------------------
// 9. Phase 2 — form lifecycle. Two states, reversible, and no self-transition.
// ---------------------------------------------------------------------------
Check("Draft can be published",
    FormLifecycleRules.CanTransition(FormStatus.Draft, FormStatus.Published));

Check("Published can be reverted to draft",
    FormLifecycleRules.CanTransition(FormStatus.Published, FormStatus.Draft));

Check("Publishing an already-published form is refused",
    !FormLifecycleRules.CanTransition(FormStatus.Published, FormStatus.Published));

Check("Reverting an already-draft form is refused",
    !FormLifecycleRules.CanTransition(FormStatus.Draft, FormStatus.Draft));

Check("A refused same-state transition explains itself",
    FormLifecycleRules.DescribeTransitionFailure(FormStatus.Draft, FormStatus.Draft)
        == "The form is already Draft.");

Check("An allowed transition reports no failure",
    FormLifecycleRules.DescribeTransitionFailure(FormStatus.Draft, FormStatus.Published) is null);

Check("Structure is editable only while a draft",
    FormLifecycleRules.CanEditStructure(FormStatus.Draft) &&
    !FormLifecycleRules.CanEditStructure(FormStatus.Published));

Check("Labels stay editable in both states",
    FormLifecycleRules.CanEditDescriptiveFields(FormStatus.Draft) &&
    FormLifecycleRules.CanEditDescriptiveFields(FormStatus.Published));

Check("Only a published AND active form accepts submissions",
    FormLifecycleRules.CanAcceptSubmissions(FormStatus.Published, isActive: true) &&
    !FormLifecycleRules.CanAcceptSubmissions(FormStatus.Published, isActive: false) &&
    !FormLifecycleRules.CanAcceptSubmissions(FormStatus.Draft, isActive: true));

// ---------------------------------------------------------------------------
// 10. Phase 2 — the configuration DTOs validate what the services assume.
// ---------------------------------------------------------------------------
MySetu.FormEngine.Application.Configuration.Dtos.CreateModuleRequest emptyModule = new();
results.Clear();
bool moduleValid = Validator.TryValidateObject(
    emptyModule, new ValidationContext(emptyModule), results, validateAllProperties: true);

Check("A module with no code or name fails validation", !moduleValid && results.Count == 2,
    $"errors={results.Count}");

MySetu.FormEngine.Application.Configuration.Dtos.CreateFormRequest orphanForm = new()
{
    Code = "MONTHLY",
    Name = "Monthly"
};

results.Clear();
Validator.TryValidateObject(orphanForm, new ValidationContext(orphanForm), results, true);
Check("A form request carries a module id field", orphanForm.ModuleId == Guid.Empty);

// ---------------------------------------------------------------------------
// 11. Phase 3 — field names. This is the key an answer is stored under, so a
//     mistake here loses data rather than just looking wrong.
// ---------------------------------------------------------------------------
(string Input, string Expected)[] fieldNameCases =
[
    ("incident date", "incidentDate"),
    ("  Vehicle Number  ", "VehicleNumber"),
    ("total_cost", "total_cost"),
    ("No. of Rounds", "NoOfRounds"),
    ("alreadyFine", "alreadyFine"),
    ("a b c", "aBC"),
    ("", ""),
];

foreach ((string input, string expected) in fieldNameCases)
{
    string actual = FieldNameRules.Normalise(input);
    Check($"field name \"{input}\" -> \"{expected}\"", actual == expected, $"got \"{actual}\"");
}

Check("Field names keep the author's casing, unlike codes",
    FieldNameRules.Normalise("incidentDate") == "incidentDate" &&
    CodeRules.Normalise("incidentDate") == "INCIDENTDATE");

Check("A valid field name passes", FieldNameRules.IsValid("incidentDate"));
Check("A field name starting with a digit is rejected", !FieldNameRules.IsValid("1field"));
Check("A field name with a hyphen is rejected", !FieldNameRules.IsValid("my-field"));
Check("A 65-character field name is rejected", !FieldNameRules.IsValid(new string('a', 65)));

// Reserved keys would collide with the submission envelope the engine writes.
Check("'id' is reserved", !FieldNameRules.IsValid("id"));
Check("'status' is reserved", !FieldNameRules.IsValid("status"));
Check("'__proto__' is reserved", !FieldNameRules.IsValid("__proto__"));
Check("Reserved check is case-insensitive", !FieldNameRules.IsValid("Id"));

// ---------------------------------------------------------------------------
// 12. Phase 3 — structure validation. Every rejection below is something that
//     would otherwise fail confusingly at render time, or silently lose answers.
// ---------------------------------------------------------------------------
static SaveFieldRequest Field(
    ComponentType type,
    string name,
    string? masterCode = null,
    List<LookupOptionDto>? options = null,
    FieldValidationDto? validation = null,
    int columnSpan = 12) => new()
{
    ComponentType = type,
    FieldName = name,
    Label = name,
    MasterCode = masterCode,
    StaticOptions = options ?? [],
    Validation = validation ?? new FieldValidationDto(),
    ColumnSpan = columnSpan
};

static SaveFormStructureRequest Structure(params SaveFieldRequest[] fields) => new()
{
    Sections =
    [
        new SaveSectionRequest
        {
            Code = "DETAILS",
            Title = "Details",
            Rows = [new SaveRowRequest { Fields = fields.ToList() }]
        }
    ]
};

FormStructureValidator.Outcome valid = FormStructureValidator.Validate(
    Structure(
        Field(ComponentType.Textbox, "vehicleNumber"),
        Field(ComponentType.Date, "inspectionDate"),
        Field(ComponentType.Dropdown, "vehicleType", masterCode: "VEHICLE_TYPE")));

Check("A sound structure validates", valid.IsValid,
    string.Join("; ", valid.Errors.Select(e => $"{e.Key}={string.Join(",", e.Value)}")));

Check("Referenced master codes are collected for the service to check",
    valid.ReferencedMasterCodes.Count == 1 && valid.ReferencedMasterCodes.Contains("VEHICLE_TYPE"));

FormStructureValidator.Outcome empty = FormStructureValidator.Validate(new SaveFormStructureRequest());
Check("A form with no sections is rejected", !empty.IsValid && empty.Errors.ContainsKey("sections"));

FormStructureValidator.Outcome duplicate = FormStructureValidator.Validate(
    Structure(
        Field(ComponentType.Textbox, "vehicleNumber"),
        Field(ComponentType.Textarea, "vehicleNumber")));

Check("Two fields with the same name are rejected",
    !duplicate.IsValid &&
    duplicate.Errors.Values.Any(messages => messages.Any(m => m.Contains("already used"))));

FormStructureValidator.Outcome noOptions = FormStructureValidator.Validate(
    Structure(Field(ComponentType.Dropdown, "result")));

Check("A dropdown with no master and no options is rejected", !noOptions.IsValid);

FormStructureValidator.Outcome bothSources = FormStructureValidator.Validate(
    Structure(Field(ComponentType.Radio, "result", masterCode: "RESULT",
        options: [new LookupOptionDto { Value = "P", Label = "Pass" }])));

Check("A radio with BOTH a master and fixed options is rejected", !bothSources.IsValid);

FormStructureValidator.Outcome optionsOnTextbox = FormStructureValidator.Validate(
    Structure(Field(ComponentType.Textbox, "notes", masterCode: "SOMETHING")));

Check("Options on a textbox are rejected", !optionsOnTextbox.IsValid);

FormStructureValidator.Outcome duplicateOptionValue = FormStructureValidator.Validate(
    Structure(Field(ComponentType.Dropdown, "result", options:
    [
        new LookupOptionDto { Value = "P", Label = "Pass" },
        new LookupOptionDto { Value = "P", Label = "Passed" }
    ])));

Check("Two fixed options with the same value are rejected", !duplicateOptionValue.IsValid);

FormStructureValidator.Outcome badSpan = FormStructureValidator.Validate(
    Structure(Field(ComponentType.Textbox, "notes", columnSpan: 13)));

Check("A column span above 12 is rejected", !badSpan.IsValid);

FormStructureValidator.Outcome badLengths = FormStructureValidator.Validate(
    Structure(Field(ComponentType.Textbox, "notes",
        validation: new FieldValidationDto { MinLength = 10, MaxLength = 5 })));

Check("Minimum length greater than maximum is rejected", !badLengths.IsValid);

FormStructureValidator.Outcome lengthOnDate = FormStructureValidator.Validate(
    Structure(Field(ComponentType.Date, "when",
        validation: new FieldValidationDto { MaxLength = 5 })));

Check("Length limits on a date field are rejected", !lengthOnDate.IsValid);

FormStructureValidator.Outcome rangeOnText = FormStructureValidator.Validate(
    Structure(Field(ComponentType.Textbox, "notes",
        validation: new FieldValidationDto { Minimum = 1, Maximum = 10 })));

Check("Minimum/maximum on a text field are rejected", !rangeOnText.IsValid);

FormStructureValidator.Outcome decimalsOnWholeNumber = FormStructureValidator.Validate(
    Structure(Field(ComponentType.Number, "count",
        validation: new FieldValidationDto { DecimalPlaces = 2 })));

Check("Decimal places on a whole-number field are rejected", !decimalsOnWholeNumber.IsValid);

FormStructureValidator.Outcome decimalsOk = FormStructureValidator.Validate(
    Structure(Field(ComponentType.Decimal, "rate",
        validation: new FieldValidationDto { DecimalPlaces = 2, Minimum = 0, Maximum = 100 })));

Check("Decimal places on a decimal field are accepted", decimalsOk.IsValid,
    string.Join("; ", decimalsOk.Errors.Keys));

FormStructureValidator.Outcome emptyRow = FormStructureValidator.Validate(new SaveFormStructureRequest
{
    Sections = [new SaveSectionRequest { Code = "S", Title = "S", Rows = [new SaveRowRequest()] }]
});

Check("An empty row is reported", !emptyRow.IsValid);

Check("Errors are keyed by path so the builder can point at the field",
    duplicate.Errors.Keys.Any(k => k.StartsWith("sections[0].rows[0].fields[1]")),
    string.Join("|", duplicate.Errors.Keys));

// Component traits drive both validation and the renderer's choices.
Check("Only dropdown and radio need options",
    ComponentTypeTraits.NeedsOptions(ComponentType.Dropdown) &&
    ComponentTypeTraits.NeedsOptions(ComponentType.Radio) &&
    !ComponentTypeTraits.NeedsOptions(ComponentType.Textbox) &&
    !ComponentTypeTraits.NeedsOptions(ComponentType.Checkbox));

Check("Number and Decimal are the numeric types",
    ComponentTypeTraits.IsNumeric(ComponentType.Number) &&
    ComponentTypeTraits.IsNumeric(ComponentType.Decimal) &&
    !ComponentTypeTraits.IsNumeric(ComponentType.Date));

Check("Every component type is covered by exactly one trait group",
    Enum.GetValues<ComponentType>().All(type =>
        ComponentTypeTraits.NeedsOptions(type) ||
        ComponentTypeTraits.IsNumeric(type) ||
        ComponentTypeTraits.IsText(type) ||
        ComponentTypeTraits.IsBoolean(type) ||
        ComponentTypeTraits.IsContainer(type) ||
        type == ComponentType.Date ||
        type == ComponentType.User));

// -------------------------------------------------------------- Phase 5: tables

static SaveFieldRequest Table(
    string name,
    TableConfigDto? config = null,
    params SaveFieldRequest[] columns) => new()
{
    ComponentType = ComponentType.Table,
    FieldName = name,
    Label = name,
    ColumnSpan = 12,
    Table = config ?? new TableConfigDto { MinRows = 1 },
    Columns = columns.ToList()
};

static SaveFieldRequest Column(
    ComponentType type,
    string name,
    bool showTotal = false,
    string? masterCode = null) => new()
{
    ComponentType = type,
    FieldName = name,
    Label = name,
    ColumnSpan = 4,
    MasterCode = masterCode,
    Table = new TableConfigDto { ShowTotal = showTotal }
};

FormStructureValidator.Outcome goodTable = FormStructureValidator.Validate(
    Structure(Table("lineItems", null,
        Column(ComponentType.Dropdown, "material", masterCode: "MATERIAL"),
        Column(ComponentType.Decimal, "quantity", showTotal: true))));

Check("A table with columns validates", goodTable.IsValid,
    string.Join("; ", goodTable.Errors.Select(e => $"{e.Key}={string.Join(",", e.Value)}")));

Check("A master referenced by a COLUMN is collected for the service to check",
    goodTable.ReferencedMasterCodes.Contains("MATERIAL"));

Check("A table with no columns is rejected",
    !FormStructureValidator.Validate(Structure(Table("empty"))).IsValid);

FormStructureValidator.Outcome nested = FormStructureValidator.Validate(
    Structure(Table("outer", null, Table("inner", null, Column(ComponentType.Textbox, "x")))));

Check("A table inside a table is rejected", !nested.IsValid);

Check("The nesting rejection is keyed by the inner column's path",
    nested.Errors.Keys.Any(key => key.Contains("columns[0].componentType")),
    string.Join("; ", nested.Errors.Keys));

Check("A textarea cannot be a table column",
    !FormStructureValidator.Validate(
        Structure(Table("t", null, Column(ComponentType.Textarea, "notes")))).IsValid);

Check("A radio cannot be a table column",
    !FormStructureValidator.Validate(
        Structure(Table("t", null, Column(ComponentType.Radio, "choice")))).IsValid);

Check("A column name clashing with a top-level field is rejected",
    !FormStructureValidator.Validate(
        Structure(
            Field(ComponentType.Textbox, "quantity"),
            Table("t", null, Column(ComponentType.Decimal, "quantity")))).IsValid);

Check("Two tables cannot share a column name",
    !FormStructureValidator.Validate(
        Structure(
            Table("a", null, Column(ComponentType.Decimal, "quantity")),
            Table("b", null, Column(ComponentType.Decimal, "quantity")))).IsValid);

Check("Minimum rows greater than maximum rows is rejected",
    !FormStructureValidator.Validate(
        Structure(Table("t", new TableConfigDto { MinRows = 5, MaxRows = 2 },
            Column(ComponentType.Textbox, "x")))).IsValid);

Check("A table nobody can add rows to, with no minimum, is rejected",
    !FormStructureValidator.Validate(
        Structure(Table("t", new TableConfigDto { AllowAddRows = false },
            Column(ComponentType.Textbox, "x")))).IsValid);

Check("A total on a date column is rejected",
    !FormStructureValidator.Validate(
        Structure(Table("t", null, Column(ComponentType.Date, "when", showTotal: true)))).IsValid);

Check("A total on a top-level field is rejected",
    !FormStructureValidator.Validate(
        Structure(new SaveFieldRequest
        {
            ComponentType = ComponentType.Decimal,
            FieldName = "total",
            Label = "Total",
            ColumnSpan = 6,
            Table = new TableConfigDto { ShowTotal = true }
        })).IsValid);

Check("Row limits on something that is not a table are rejected",
    !FormStructureValidator.Validate(
        Structure(new SaveFieldRequest
        {
            ComponentType = ComponentType.Textbox,
            FieldName = "notes",
            Label = "Notes",
            ColumnSpan = 6,
            Table = new TableConfigDto { MinRows = 2 }
        })).IsValid);

Check("Columns on something that is not a table are rejected",
    !FormStructureValidator.Validate(
        Structure(new SaveFieldRequest
        {
            ComponentType = ComponentType.Textbox,
            FieldName = "notes",
            Label = "Notes",
            ColumnSpan = 6,
            Columns = [Column(ComponentType.Textbox, "inner")]
        })).IsValid);

Check("A column still obeys the ordinary field rules",
    !FormStructureValidator.Validate(
        Structure(Table("t", null, Column(ComponentType.Dropdown, "noSource")))).IsValid);

Check("Exactly the seven allowed types can be a column (Phase 10 added User)",
    Enum.GetValues<ComponentType>().Count(ComponentTypeTraits.CanBeTableColumn) == 7);

Check("A table is the only container type",
    Enum.GetValues<ComponentType>().Count(ComponentTypeTraits.IsContainer) == 1);

// ------------------------------------------------- Phase 6: the formula engine

static decimal? Eval(string formula, Dictionary<string, decimal?>? values = null,
    Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, decimal?>>>? tables = null)
{
    FormulaParser.Result parsed = FormulaParser.Parse(formula);

    if (!parsed.IsValid)
    {
        throw new InvalidOperationException($"'{formula}' did not parse: {parsed.Error}");
    }

    return FormulaEvaluator.Evaluate(parsed.Node!, new FormulaEvaluator.Context(
        values ?? new Dictionary<string, decimal?>(),
        tables ?? new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, decimal?>>>()));
}

static string Shape(string formula) => FormulaParser.ToText(FormulaParser.Parse(formula).Node!);

Check("Arithmetic", Eval("2 + 3 * 4") == 14m, $"{Eval("2 + 3 * 4")}");
Check("Brackets beat precedence", Eval("(2 + 3) * 4") == 20m);
Check("Unary minus", Eval("-5 + 2") == -3m);
Check("Decimals are exact, not floating point", Eval("0.1 + 0.2") == 0.3m, $"{Eval("0.1 + 0.2")}");

Check("Precedence is encoded in the tree, not re-derived",
    Shape("a + b * c") == "(a + (b * c))", Shape("a + b * c"));

Check("Comparison binds loosest",
    Shape("a + b > c") == "((a + b) > c)", Shape("a + b > c"));

var qty = new Dictionary<string, decimal?> { ["quantity"] = 4m, ["rate"] = 2.5m };

Check("Field references resolve", Eval("quantity * rate", qty) == 10m);

Check("An unanswered field is zero, so a half-filled form still totals",
    Eval("quantity * missing", qty) == 0m);

Check("Division by zero is empty, not an error and not infinity",
    Eval("quantity / 0", qty) is null);

Check("Comparisons produce 1 and 0",
    Eval("3 > 2") == 1m && Eval("2 > 3") == 0m);

Check("if() picks a branch", Eval("if(3 > 2, 10, 20)") == 10m);
Check("if() treats an unanswered condition as false",
    Eval("if(missing, 10, 20)", qty) == 20m);

Check("round() rounds away from zero, like a spreadsheet",
    Eval("round(2.5, 0)") == 3m && Eval("round(-2.5, 0)") == -3m);

Check("abs()", Eval("abs(0 - 7)") == 7m);

var rows = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, decimal?>>>
{
    ["lineItems"] =
    [
        new Dictionary<string, decimal?> { ["amount"] = 10m, ["qty"] = 2m },
        new Dictionary<string, decimal?> { ["amount"] = 15m, ["qty"] = null },
        new Dictionary<string, decimal?> { ["amount"] = 5m,  ["qty"] = 4m }
    ]
};

Check("sum() over a table column", Eval("sum(lineItems.amount)", null, rows) == 30m,
    $"{Eval("sum(lineItems.amount)", null, rows)}");

Check("count() counts the values present, not the rows",
    Eval("count(lineItems.qty)", null, rows) == 2m);

Check("avg() skips empty cells rather than treating them as zero",
    Eval("avg(lineItems.qty)", null, rows) == 3m,
    $"{Eval("avg(lineItems.qty)", null, rows)}");

Check("min() and max() over a column",
    Eval("min(lineItems.amount)", null, rows) == 5m &&
    Eval("max(lineItems.amount)", null, rows) == 15m);

Check("sum() over a missing table is zero, not an error",
    Eval("sum(nothing.here)", null, rows) == 0m);

Check("An aggregate composes with arithmetic",
    Eval("sum(lineItems.amount) * 1.18", null, rows) == 35.4m,
    $"{Eval("sum(lineItems.amount) * 1.18", null, rows)}");

Check("sum() also takes plain arguments", Eval("sum(1, 2, 3)") == 6m);

Check("A blank formula is rejected", !FormulaParser.Parse("  ").IsValid);
Check("An unclosed bracket is rejected", !FormulaParser.Parse("(1 + 2").IsValid);
Check("A dangling operator is rejected", !FormulaParser.Parse("1 +").IsValid);
Check("An unknown function is rejected", !FormulaParser.Parse("frobnicate(1)").IsValid);
Check("A single = is rejected with advice", 
    FormulaParser.Parse("a = b").Error?.Contains("==") == true,
    FormulaParser.Parse("a = b").Error);

Check("round() insists on two arguments", !FormulaParser.Parse("round(1)").IsValid);
Check("if() insists on three", !FormulaParser.Parse("if(1, 2)").IsValid);
Check("A bare column outside an aggregate is rejected",
    !FormulaParser.Parse("round(lineItems.amount, 2)").IsValid);

Check("A semicolon is not a formula character", !FormulaParser.Parse("1; drop table").IsValid);
Check("A quoted string is not a formula", !FormulaParser.Parse("\"abc\"").IsValid);
Check("A formula over 500 characters is rejected",
    !FormulaParser.Parse(new string('1', 501)).IsValid);

List<string> refFields = [];
List<string> refTables = [];
FormulaParser.CollectReferences(
    FormulaParser.Parse("quantity * rate + sum(lineItems.amount)").Node!, refFields, refTables);

Check("References are collected from the tree, so function names are not mistaken for fields",
    refFields.Count == 2 && refFields.Contains("quantity") && refFields.Contains("rate") &&
    refTables.Count == 1 && refTables.Contains("lineItems"),
    $"fields={string.Join(",", refFields)} tables={string.Join(",", refTables)}");

Check("A computed value formats to its decimal places",
    FormulaEvaluator.Format(10.456m, 2) == "10.46" &&
    FormulaEvaluator.Format(10m, 0) == "10" &&
    FormulaEvaluator.Format(null, 2) is null,
    FormulaEvaluator.Format(10.456m, 2));

// ---------------------------------------------- Phase 6: the dependency graph

static DependencyGraph.Result Graph(params (string node, string[] reads)[] pairs)
    => DependencyGraph.Order(pairs.ToDictionary(
        pair => pair.node,
        pair => (IReadOnlyCollection<string>)pair.reads));

DependencyGraph.Result chain = Graph(
    ("grandTotal", ["total"]),
    ("total", ["quantity", "rate"]));

Check("Dependencies are evaluated before the fields that read them",
    !chain.HasCycle &&
    chain.Order.ToList().IndexOf("total") < chain.Order.ToList().IndexOf("grandTotal"),
    string.Join(" -> ", chain.Order));

Check("A field reading only plain inputs still gets an order",
    Graph(("total", ["quantity"])).Order.Count == 1);

DependencyGraph.Result loop = Graph(("a", ["b"]), ("b", ["a"]));

Check("A two-field cycle is caught", loop.HasCycle, string.Join(" -> ", loop.Order));

Check("The cycle names the fields involved",
    loop.Cycle.Contains("a") && loop.Cycle.Contains("b"),
    string.Join(" -> ", loop.Cycle));

Check("A three-field cycle is caught",
    Graph(("a", ["b"]), ("b", ["c"]), ("c", ["a"])).HasCycle);

Check("A field that reads itself is caught",
    Graph(("a", ["a"])).HasCycle);

Check("A diamond is not a cycle",
    !Graph(("d", ["b", "c"]), ("b", ["a"]), ("c", ["a"]), ("a", [])).HasCycle);

DependencyGraph.Result stable = Graph(("b", ["a"]), ("c", ["a"]), ("a", []));

Check("The order is deterministic, so the same form always evaluates the same way",
    string.Join(",", stable.Order) == string.Join(",", Graph(("c", ["a"]), ("b", ["a"]), ("a", [])).Order),
    string.Join(",", stable.Order));

// ------------------------------------------------- Phase 6: the rule evaluator

static bool Fires(RuleCondition condition, params (string field, string? value)[] answers)
    => RuleEvaluator.Matches(condition,
        answers.ToDictionary(a => a.field, a => a.value));

static RuleCondition Cond(string field, ConditionOperator op, string? value = null,
    params string[] values) => new()
{
    Field = field, Operator = op, Value = value, Values = values.ToList()
};

Check("equals", Fires(Cond("x", ConditionOperator.Equals, "YES"), ("x", "YES")));
Check("equals ignores case", Fires(Cond("x", ConditionOperator.Equals, "yes"), ("x", "YES")));
Check("equals compares numbers numerically, so 5 matches 5.0",
    Fires(Cond("x", ConditionOperator.Equals, "5"), ("x", "5.0")));
Check("equals compares booleans as booleans",
    Fires(Cond("x", ConditionOperator.Equals, "true"), ("x", "True")));
Check("notEquals", Fires(Cond("x", ConditionOperator.NotEquals, "NO"), ("x", "YES")));

Check("greaterThan", Fires(Cond("x", ConditionOperator.GreaterThan, "3"), ("x", "4")));
Check("greaterOrEqual", Fires(Cond("x", ConditionOperator.GreaterOrEqual, "4"), ("x", "4")));
Check("lessThan", Fires(Cond("x", ConditionOperator.LessThan, "5"), ("x", "4")));

Check("A numeric comparison against text is false, not an error",
    !Fires(Cond("x", ConditionOperator.GreaterThan, "3"), ("x", "abc")));

Check("contains", Fires(Cond("x", ConditionOperator.Contains, "ccid"), ("x", "Accident")));
Check("startsWith", Fires(Cond("x", ConditionOperator.StartsWith, "Acc"), ("x", "Accident")));

Check("isEmpty on a missing field", Fires(Cond("x", ConditionOperator.IsEmpty)));
Check("isEmpty on whitespace", Fires(Cond("x", ConditionOperator.IsEmpty), ("x", "   ")));
Check("isNotEmpty", Fires(Cond("x", ConditionOperator.IsNotEmpty), ("x", "a")));

Check("isOneOf", Fires(Cond("x", ConditionOperator.IsOneOf, null, "A", "B"), ("x", "B")));
Check("isOneOf misses", !Fires(Cond("x", ConditionOperator.IsOneOf, null, "A", "B"), ("x", "C")));

var answers = new Dictionary<string, string?> { ["a"] = "1", ["b"] = "2" };

Check("all requires every child",
    RuleEvaluator.Matches(new ConditionGroup
    {
        All =
        [
            new ConditionGroup { Condition = Cond("a", ConditionOperator.Equals, "1") },
            new ConditionGroup { Condition = Cond("b", ConditionOperator.Equals, "2") }
        ]
    }, answers));

Check("all fails when one child fails",
    !RuleEvaluator.Matches(new ConditionGroup
    {
        All =
        [
            new ConditionGroup { Condition = Cond("a", ConditionOperator.Equals, "1") },
            new ConditionGroup { Condition = Cond("b", ConditionOperator.Equals, "9") }
        ]
    }, answers));

Check("any needs only one child",
    RuleEvaluator.Matches(new ConditionGroup
    {
        Any =
        [
            new ConditionGroup { Condition = Cond("a", ConditionOperator.Equals, "9") },
            new ConditionGroup { Condition = Cond("b", ConditionOperator.Equals, "2") }
        ]
    }, answers));

Check("Groups nest, so 'a AND (b OR c)' is expressible",
    RuleEvaluator.Matches(new ConditionGroup
    {
        All =
        [
            new ConditionGroup { Condition = Cond("a", ConditionOperator.Equals, "1") },
            new ConditionGroup
            {
                Any =
                [
                    new ConditionGroup { Condition = Cond("b", ConditionOperator.Equals, "9") },
                    new ConditionGroup { Condition = Cond("b", ConditionOperator.Equals, "2") }
                ]
            }
        ]
    }, answers));

Check("An unfinished condition is harmless rather than hiding half the form",
    RuleEvaluator.Matches(new ConditionGroup(), answers));

Check("Every action has an opposite, which is what makes rules order-independent",
    Enum.GetValues<RuleAction>().All(action =>
        RuleActions.Opposite(RuleActions.Opposite(action)) == action));

Check("Only show and hide apply to a whole section",
    RuleActions.AppliesToSection(RuleAction.Show) &&
    RuleActions.AppliesToSection(RuleAction.Hide) &&
    !RuleActions.AppliesToSection(RuleAction.Require));

// ------------------------------- Phase 6: formulas and rules through the validator

static SaveFieldRequest Calc(string name, string formula, ComponentType type = ComponentType.Decimal)
    => new()
    {
        ComponentType = type,
        FieldName = name,
        Label = name,
        ColumnSpan = 6,
        Formula = formula
    };

static SaveFormStructureRequest WithRules(SaveFieldRequest[] fields, params SaveRuleRequest[] rules)
    => new()
    {
        Sections =
        [
            new SaveSectionRequest
            {
                Code = "DETAILS",
                Title = "Details",
                Rows = [new SaveRowRequest { Fields = fields.ToList() }]
            }
        ],
        Rules = rules.ToList()
    };

static SaveRuleRequest Rule(string code, ConditionGroupDto condition, params RuleActionDto[] actions)
    => new()
    {
        Code = code, Name = code, Condition = condition, Actions = actions.ToList()
    };

static ConditionGroupDto Leaf(string field, ConditionOperator op, string? value = null)
    => new() { Condition = new RuleConditionDto { Field = field, Operator = op, Value = value } };

static RuleActionDto Act(RuleTargetKind kind, string target, RuleAction action)
    => new() { Kind = kind, Target = target, Action = action };

FormStructureValidator.Outcome calcOk = FormStructureValidator.Validate(
    WithRules([Field(ComponentType.Decimal, "quantity"), Field(ComponentType.Decimal, "rate"),
               Calc("total", "quantity * rate")]));

Check("A sound formula validates", calcOk.IsValid,
    string.Join("; ", calcOk.Errors.Select(e => $"{e.Key}={string.Join(",", e.Value)}")));

Check("A formula on a text field is rejected",
    !FormStructureValidator.Validate(
        WithRules([Calc("notes", "1 + 1", ComponentType.Textbox)])).IsValid);

Check("A formula that does not parse is rejected, with the parser's own message",
    FormStructureValidator.Validate(WithRules([Calc("total", "1 +")]))
        .Errors.Values.SelectMany(v => v).Any(m => m.Contains("incomplete")),
    string.Join("; ", FormStructureValidator.Validate(WithRules([Calc("total", "1 +")]))
        .Errors.Values.SelectMany(v => v)));

Check("A formula referring to a field that does not exist is rejected",
    !FormStructureValidator.Validate(WithRules([Calc("total", "ghost * 2")])).IsValid);

Check("A formula referring to a date field is rejected",
    !FormStructureValidator.Validate(
        WithRules([Field(ComponentType.Date, "when"), Calc("total", "when * 2")])).IsValid);

Check("A formula may read a checkbox, because it reads as 1 or 0",
    FormStructureValidator.Validate(
        WithRules([Field(ComponentType.Checkbox, "isUrgent"),
                   Calc("total", "if(isUrgent, 10, 5)")])).IsValid);

Check("A formula may read a field declared later on the form",
    FormStructureValidator.Validate(
        WithRules([Calc("total", "quantity * 2"), Field(ComponentType.Decimal, "quantity")])).IsValid);

FormStructureValidator.Outcome cycle = FormStructureValidator.Validate(
    WithRules([Calc("alpha", "beta + 1"), Calc("beta", "alpha + 1")]));

Check("Two formulas that depend on each other are refused AT SAVE TIME", !cycle.IsValid);

Check("The loop is named in the message",
    cycle.Errors.TryGetValue("formulas", out string[]? loopMessages) &&
    loopMessages[0].Contains("loop"),
    string.Join("; ", cycle.Errors.Keys));

Check("A formula that reads itself is refused",
    !FormStructureValidator.Validate(WithRules([Calc("alpha", "alpha + 1")])).IsValid);

Check("A chain of three formulas is fine",
    FormStructureValidator.Validate(WithRules([
        Field(ComponentType.Decimal, "baseValue"),
        Calc("stepOne", "baseValue * 2"),
        Calc("stepTwo", "stepOne * 2"),
        Calc("stepThree", "stepTwo * 2")])).IsValid,
    string.Join("; ", FormStructureValidator.Validate(WithRules([
        Field(ComponentType.Decimal, "baseValue"),
        Calc("stepOne", "baseValue * 2"),
        Calc("stepTwo", "stepOne * 2"),
        Calc("stepThree", "stepTwo * 2")])).Errors.Keys));

Check("A formula may sum a table column",
    FormStructureValidator.Validate(WithRules([
        Table("lineItems", null, Column(ComponentType.Decimal, "amount")),
        Calc("total", "sum(lineItems.amount)")])).IsValid,
    string.Join("; ", FormStructureValidator.Validate(WithRules([
        Table("lineItems", null, Column(ComponentType.Decimal, "amount")),
        Calc("total", "sum(lineItems.amount)")])).Errors.Keys));

Check("A formula naming a column without an aggregate is refused, with advice",
    FormStructureValidator.Validate(WithRules([
        Table("lineItems", null, Column(ComponentType.Decimal, "amount")),
        Calc("total", "amount * 2")]))
        .Errors.Values.SelectMany(v => v).Any(m => m.Contains("sum(lineItems.amount)")));

// ---- rules

FormStructureValidator.Outcome ruleOk = FormStructureValidator.Validate(
    WithRules([Field(ComponentType.Textbox, "hasAccident"), Field(ComponentType.Date, "accidentDate")],
        Rule("SHOW_ACCIDENT", Leaf("hasAccident", ConditionOperator.Equals, "YES"),
            Act(RuleTargetKind.Field, "accidentDate", RuleAction.Show),
            Act(RuleTargetKind.Section, "DETAILS", RuleAction.Show))));

Check("A sound rule validates", ruleOk.IsValid,
    string.Join("; ", ruleOk.Errors.Select(e => $"{e.Key}={string.Join(",", e.Value)}")));

Check("A rule with no condition is refused, because it would always fire",
    !FormStructureValidator.Validate(
        WithRules([Field(ComponentType.Textbox, "driver")],
            Rule("NOCOND", new ConditionGroupDto(),
                Act(RuleTargetKind.Field, "driver", RuleAction.Hide)))).IsValid);

Check("A rule with no actions is refused, because it would do nothing",
    !FormStructureValidator.Validate(
        WithRules([Field(ComponentType.Textbox, "driver")],
            Rule("NOACT", Leaf("driver", ConditionOperator.IsNotEmpty)))).IsValid);

Check("A condition on a field that does not exist is refused",
    !FormStructureValidator.Validate(
        WithRules([Field(ComponentType.Textbox, "driver")],
            Rule("GHOSTCOND", Leaf("ghostField", ConditionOperator.IsNotEmpty),
                Act(RuleTargetKind.Field, "driver", RuleAction.Hide)))).IsValid);

Check("An action on a field that does not exist is refused",
    !FormStructureValidator.Validate(
        WithRules([Field(ComponentType.Textbox, "driver")],
            Rule("GHOSTACT", Leaf("driver", ConditionOperator.IsNotEmpty),
                Act(RuleTargetKind.Field, "ghostField", RuleAction.Hide)))).IsValid);

Check("An action on a section that does not exist is refused",
    !FormStructureValidator.Validate(
        WithRules([Field(ComponentType.Textbox, "driver")],
            Rule("GHOSTSEC", Leaf("driver", ConditionOperator.IsNotEmpty),
                Act(RuleTargetKind.Section, "NO_SUCH_SECTION", RuleAction.Hide)))).IsValid);

Check("Requiring a whole section is refused — only show and hide apply",
    !FormStructureValidator.Validate(
        WithRules([Field(ComponentType.Textbox, "driver")],
            Rule("SECREQ", Leaf("driver", ConditionOperator.IsNotEmpty),
                Act(RuleTargetKind.Section, "DETAILS", RuleAction.Require)))).IsValid);

Check("An operator that needs a value and has none is refused",
    !FormStructureValidator.Validate(
        WithRules([Field(ComponentType.Textbox, "driver")],
            Rule("NOVALUE", Leaf("driver", ConditionOperator.Equals),
                Act(RuleTargetKind.Field, "driver", RuleAction.Hide)))).IsValid);

FormStructureValidator.Outcome emptyOk = FormStructureValidator.Validate(
    WithRules([Field(ComponentType.Textbox, "driver"), Field(ComponentType.Textbox, "helper")],
        Rule("EMPTYOK", Leaf("driver", ConditionOperator.IsEmpty),
            Act(RuleTargetKind.Field, "helper", RuleAction.Hide))));

Check("isEmpty needs no value", emptyOk.IsValid,
    string.Join("; ", emptyOk.Errors.Select(e => $"{e.Key}={string.Join(",", e.Value)}")));

Check("Two rules with the same code are refused",
    !FormStructureValidator.Validate(
        WithRules([Field(ComponentType.Textbox, "driver"), Field(ComponentType.Textbox, "helper")],
            Rule("SAME", Leaf("driver", ConditionOperator.IsEmpty),
                Act(RuleTargetKind.Field, "helper", RuleAction.Hide)),
            Rule("SAME", Leaf("driver", ConditionOperator.IsNotEmpty),
                Act(RuleTargetKind.Field, "helper", RuleAction.Show)))).IsValid);

FormStructureValidator.Outcome columnTarget = FormStructureValidator.Validate(
    WithRules([Field(ComponentType.Textbox, "driver"),
               Table("checks", null, Column(ComponentType.Textbox, "note"))],
        Rule("COLTARGET", Leaf("driver", ConditionOperator.IsNotEmpty),
            Act(RuleTargetKind.Field, "note", RuleAction.Require))));

Check("A rule may target a table column", columnTarget.IsValid,
    string.Join("; ", columnTarget.Errors.Select(e => $"{e.Key}={string.Join(",", e.Value)}")));

Check("Rule errors are keyed by path, so the builder can point at the rule",
    FormStructureValidator.Validate(
        WithRules([Field(ComponentType.Textbox, "driver")],
            Rule("PATHED", Leaf("ghostField", ConditionOperator.IsNotEmpty),
                Act(RuleTargetKind.Field, "driver", RuleAction.Hide))))
        .Errors.Keys.Any(k => k.StartsWith("rules[0].condition")),
    string.Join("; ", FormStructureValidator.Validate(
        WithRules([Field(ComponentType.Textbox, "driver")],
            Rule("PATHED", Leaf("ghostField", ConditionOperator.IsNotEmpty),
                Act(RuleTargetKind.Field, "driver", RuleAction.Hide)))).Errors.Keys));

// ------------------------------------ Phase 6: the whole-form evaluator

static FormFieldDto Dto(ComponentType type, string name, bool required = false,
    bool hidden = false, bool readOnly = false, string? formula = null,
    params FormFieldDto[] columns) => new()
{
    ComponentType = type,
    FieldName = name,
    Label = name,
    IsRequired = required,
    IsHidden = hidden,
    IsReadOnly = readOnly,
    ColumnSpan = 6,
    Formula = formula,
    IsCalculated = !string.IsNullOrWhiteSpace(formula),
    Columns = columns.ToList()
};

static FormDefinitionContractDto Form(FormFieldDto[] fields, params FormRuleDto[] rules) => new()
{
    Code = "F", Name = "F",
    Sections =
    [
        new FormSectionDto
        {
            Code = "MAIN", Title = "Main",
            Rows = [new FormRowDto { Fields = fields.ToList() }]
        }
    ],
    Rules = rules.ToList()
};

static FormRuleDto RuleDto(ConditionGroupDto condition, params RuleActionDto[] actions)
    => new() { Code = "R", Name = "R", IsActive = true, Condition = condition, Actions = actions.ToList() };

static EvaluateResponseDto Run(FormDefinitionContractDto form,
    params (string field, object? value)[] answers)
    => FormEvaluator.Evaluate(form, answers.ToDictionary(a => a.field, a => a.value));

var calcForm = Form([
    Dto(ComponentType.Decimal, "quantity"),
    Dto(ComponentType.Decimal, "rate"),
    Dto(ComponentType.Decimal, "total", formula: "quantity * rate"),
    Dto(ComponentType.Decimal, "grandTotal", formula: "total * 1.18")]);

EvaluateResponseDto calcRun = Run(calcForm, ("quantity", "4"), ("rate", "2.5"));

Check("The server computes a formula", calcRun.Calculated["total"] == "10.00",
    calcRun.Calculated["total"]);

Check("A formula reading another formula sees its FRESH value, not a stale one",
    calcRun.Calculated["grandTotal"] == "11.80", calcRun.Calculated["grandTotal"]);

Check("The evaluation order puts dependencies first",
    calcRun.EvaluationOrder.ToList().IndexOf("total") <
    calcRun.EvaluationOrder.ToList().IndexOf("grandTotal"),
    string.Join(" -> ", calcRun.EvaluationOrder));

Check("A calculated field is read-only, whatever the definition said",
    calcRun.Fields.First(f => f.FieldName == "total").IsReadOnly);

Check("Answers arriving as numbers work as well as strings",
    Run(calcForm, ("quantity", 4), ("rate", 2.5m)).Calculated["total"] == "10.00");

var tableForm = Form([
    Dto(ComponentType.Table, "lineItems", columns:
    [
        Dto(ComponentType.Decimal, "amount")
    ]),
    Dto(ComponentType.Decimal, "total", formula: "sum(lineItems.amount)")]);

EvaluateResponseDto tableRun = Run(tableForm,
    ("lineItems", new List<object?>
    {
        new Dictionary<string, object?> { ["amount"] = "10" },
        new Dictionary<string, object?> { ["amount"] = "15.5" }
    }));

Check("The server sums a table column", tableRun.Calculated["total"] == "25.50",
    tableRun.Calculated["total"]);

Check("An empty table sums to zero rather than failing",
    Run(tableForm, ("lineItems", new List<object?>())).Calculated["total"] == "0.00");

// ---- rules

var ruleForm = Form(
    [Dto(ComponentType.Textbox, "hasAccident"),
     Dto(ComponentType.Date, "accidentDate", hidden: true),
     Dto(ComponentType.Textbox, "systemRef", hidden: true)],
    RuleDto(new ConditionGroupDto
        {
            Condition = new RuleConditionDto
            {
                Field = "hasAccident", Operator = ConditionOperator.Equals, Value = "YES"
            }
        },
        new RuleActionDto
        {
            Kind = RuleTargetKind.Field, Target = "accidentDate", Action = RuleAction.Show
        },
        new RuleActionDto
        {
            Kind = RuleTargetKind.Field, Target = "accidentDate", Action = RuleAction.Require
        }));

EvaluateResponseDto fired = Run(ruleForm, ("hasAccident", "YES"));
EvaluateResponseDto quiet = Run(ruleForm, ("hasAccident", "NO"));

Check("A rule shows a field when its condition is true",
    fired.Fields.First(f => f.FieldName == "accidentDate").IsVisible);

Check("And requires it",
    fired.Fields.First(f => f.FieldName == "accidentDate").IsRequired);

Check("A rule that does not fire leaves the designed state alone",
    !quiet.Fields.First(f => f.FieldName == "accidentDate").IsVisible &&
    !quiet.Fields.First(f => f.FieldName == "accidentDate").IsRequired);

Check("Rules are applied over a reset, so turning a condition off undoes it",
    Run(ruleForm, ("hasAccident", "YES")).Fields.First(f => f.FieldName == "accidentDate").IsVisible &&
    !Run(ruleForm, ("hasAccident", "no")).Fields.First(f => f.FieldName == "accidentDate").IsVisible);

var sectionForm = new FormDefinitionContractDto
{
    Code = "F", Name = "F",
    Sections =
    [
        new FormSectionDto
        {
            Code = "MAIN", Title = "Main",
            Rows = [new FormRowDto { Fields = [Dto(ComponentType.Textbox, "hasAccident")] }]
        },
        new FormSectionDto
        {
            Code = "ACCIDENT", Title = "Accident",
            Rows =
            [
                new FormRowDto
                {
                    Fields =
                    [
                        Dto(ComponentType.Date, "accidentDate"),
                        Dto(ComponentType.Textbox, "internalRef", hidden: true)
                    ]
                }
            ]
        }
    ],
    Rules =
    [
        RuleDto(new ConditionGroupDto
            {
                Condition = new RuleConditionDto
                {
                    Field = "hasAccident", Operator = ConditionOperator.NotEquals, Value = "YES"
                }
            },
            new RuleActionDto
            {
                Kind = RuleTargetKind.Section, Target = "ACCIDENT", Action = RuleAction.Hide
            })
    ]
};

EvaluateResponseDto hiddenSection = Run(sectionForm, ("hasAccident", "NO"));

Check("Hiding a section is reported", hiddenSection.HiddenSections.Contains("ACCIDENT"),
    string.Join(",", hiddenSection.HiddenSections));

Check("And every field inside it is hidden too",
    !hiddenSection.Fields.First(f => f.FieldName == "accidentDate").IsVisible);

EvaluateResponseDto shownSection = Run(sectionForm, ("hasAccident", "YES"));

Check("Showing a section reveals its fields",
    shownSection.Fields.First(f => f.FieldName == "accidentDate").IsVisible);

Check("But NOT a field the designer hid on purpose",
    !shownSection.Fields.First(f => f.FieldName == "internalRef").IsVisible);

var lockForm = Form(
    [Dto(ComponentType.Textbox, "status"),
     Dto(ComponentType.Decimal, "quantity"),
     Dto(ComponentType.Decimal, "total", formula: "quantity * 2")],
    RuleDto(new ConditionGroupDto
        {
            Condition = new RuleConditionDto
            {
                Field = "status", Operator = ConditionOperator.Equals, Value = "CLOSED"
            }
        },
        new RuleActionDto
        {
            Kind = RuleTargetKind.Field, Target = "quantity", Action = RuleAction.Lock
        },
        new RuleActionDto
        {
            Kind = RuleTargetKind.Field, Target = "total", Action = RuleAction.Unlock
        }));

EvaluateResponseDto locked = Run(lockForm, ("status", "CLOSED"), ("quantity", "3"));

Check("A rule can lock a field", locked.Fields.First(f => f.FieldName == "quantity").IsReadOnly);

Check("But a rule can NEVER unlock a calculated field",
    locked.Fields.First(f => f.FieldName == "total").IsReadOnly);

var reactiveForm = Form(
    [Dto(ComponentType.Decimal, "quantity"),
     Dto(ComponentType.Decimal, "total", formula: "quantity * 10"),
     Dto(ComponentType.Textbox, "approverNote", hidden: true)],
    RuleDto(new ConditionGroupDto
        {
            Condition = new RuleConditionDto
            {
                Field = "total", Operator = ConditionOperator.GreaterThan, Value = "50"
            }
        },
        new RuleActionDto
        {
            Kind = RuleTargetKind.Field, Target = "approverNote", Action = RuleAction.Show
        }));

Check("A rule can react to a value the engine just calculated",
    Run(reactiveForm, ("quantity", "10")).Fields.First(f => f.FieldName == "approverNote").IsVisible &&
    !Run(reactiveForm, ("quantity", "2")).Fields.First(f => f.FieldName == "approverNote").IsVisible);

Check("An inactive rule does nothing",
    Run(Form([Dto(ComponentType.Textbox, "status"), Dto(ComponentType.Textbox, "extra", hidden: true)],
        new FormRuleDto
        {
            Code = "OFF", Name = "OFF", IsActive = false,
            Condition = new ConditionGroupDto
            {
                Condition = new RuleConditionDto
                {
                    Field = "status", Operator = ConditionOperator.IsNotEmpty
                }
            },
            Actions =
            [
                new RuleActionDto
                {
                    Kind = RuleTargetKind.Field, Target = "extra", Action = RuleAction.Show
                }
            ]
        }), ("status", "anything")).Fields.First(f => f.FieldName == "extra").IsVisible == false);

// ------------------------------------------- Phase 10: cascading choices, people

SaveFieldRequest Dependent(string name, string master, string dependsOn)
{
    SaveFieldRequest field = Field(ComponentType.Dropdown, name, masterCode: master);
    field.DependsOn = dependsOn;
    return field;
}

FormStructureValidator.Outcome cascade = FormStructureValidator.Validate(Structure(
    Field(ComponentType.Dropdown, "area", masterCode: "AREA"),
    Dependent("subArea", "SUB_AREA", "area")));

Check("A dropdown can depend on another master-list dropdown",
    cascade.IsValid && cascade.Dependencies!.Count == 1
    && cascade.Dependencies[0].ParentMasterCode == "AREA" && cascade.Dependencies[0].MasterCode == "SUB_AREA",
    string.Join("; ", cascade.Errors.SelectMany(e => e.Value)));

Check("Depending on a field that does not exist is refused",
    !FormStructureValidator.Validate(Structure(
        Field(ComponentType.Dropdown, "area", masterCode: "AREA"),
        Dependent("subArea", "SUB_AREA", "nowhere"))).IsValid);

Check("Depending on a text box is refused — it has no list to hang off",
    !FormStructureValidator.Validate(Structure(
        Field(ComponentType.Textbox, "area"),
        Dependent("subArea", "SUB_AREA", "area"))).IsValid);

SaveFieldRequest textDepends = Field(ComponentType.Textbox, "notes");
textDepends.DependsOn = "area";

Check("A text box cannot depend on anything",
    !FormStructureValidator.Validate(Structure(
        Field(ComponentType.Dropdown, "area", masterCode: "AREA"), textDepends)).IsValid);

Check("Two dropdowns depending on each other are refused as a loop",
    !FormStructureValidator.Validate(Structure(
        Dependent("area", "AREA", "subArea"),
        Dependent("subArea", "SUB_AREA", "area"))).IsValid);

SaveFieldRequest rowSubArea = Column(ComponentType.Dropdown, "rowSubArea", masterCode: "SUB_AREA");
rowSubArea.DependsOn = "rowArea";

Check("A column can depend on another column of the same row",
    FormStructureValidator.Validate(Structure(
        Table("findings", null,
            Column(ComponentType.Dropdown, "rowArea", masterCode: "AREA"), rowSubArea))).IsValid);

SaveFieldRequest rowOnTop = Column(ComponentType.Dropdown, "rowLocation", masterCode: "SUB_AREA");
rowOnTop.DependsOn = "area";

Check("A column can depend on a field outside its table",
    FormStructureValidator.Validate(Structure(
        Field(ComponentType.Dropdown, "area", masterCode: "AREA"),
        Table("findings", null, rowOnTop))).IsValid);

Check("A field outside a table cannot depend on a column (which row?)",
    !FormStructureValidator.Validate(Structure(
        Table("findings", null, Column(ComponentType.Dropdown, "rowArea", masterCode: "AREA")),
        Dependent("subArea", "SUB_AREA", "rowArea"))).IsValid);

SaveFieldRequest owner = Field(ComponentType.User, "responsiblePerson");
owner.UserRoleId = Guid.NewGuid();

FormStructureValidator.Outcome people = FormStructureValidator.Validate(Structure(owner,
    Table("actions", null, Column(ComponentType.Textbox, "action"), Column(ComponentType.User, "actionOwner"))));

Check("A User field, limited to a role, and a User column are accepted",
    people.IsValid && people.ReferencedRoleIds!.Contains(owner.UserRoleId!.Value),
    string.Join("; ", people.Errors.SelectMany(e => e.Value)));

SaveFieldRequest textWithRole = Field(ComponentType.Textbox, "notes");
textWithRole.UserRoleId = Guid.NewGuid();

Check("Only a User field can be limited to a role",
    !FormStructureValidator.Validate(Structure(textWithRole)).IsValid);

Check("A User field does not take a master list",
    !FormStructureValidator.Validate(Structure(Field(ComponentType.User, "who", masterCode: "DEPARTMENT"))).IsValid);

// The submission side: a Sub-area must sit under the Area chosen.
FormFieldDto areaDto = Dto(ComponentType.Dropdown, "area");
areaDto.Options = [new LookupOptionDto { Value = "NORTH", Label = "North" }, new LookupOptionDto { Value = "SOUTH", Label = "South" }];
FormFieldDto subDto = Dto(ComponentType.Dropdown, "subArea");
subDto.DependsOn = "area";
subDto.Options =
[
    new LookupOptionDto { Value = "N1", Label = "North yard", ParentValue = "NORTH" },
    new LookupOptionDto { Value = "S1", Label = "South gate", ParentValue = "SOUTH" }
];
FormDefinitionContractDto cascadeForm = Form([areaDto, subDto]);

SubmissionValidator.Outcome Submit(FormDefinitionContractDto form, params (string, object?)[] answers)
    => SubmissionValidator.Validate(form, answers.ToDictionary(a => a.Item1, a => a.Item2), SubmissionStatus.Submitted);

Check("A Sub-area under the Area chosen is accepted",
    Submit(cascadeForm, ("area", "NORTH"), ("subArea", "N1")).IsValid);

Check("A Sub-area under a different Area is refused on the server",
    Submit(cascadeForm, ("area", "NORTH"), ("subArea", "S1")).Errors.ContainsKey("subArea"));

Check("A Sub-area with no Area chosen is refused",
    Submit(cascadeForm, ("subArea", "N1")).Errors.ContainsKey("subArea"));

FormFieldDto rowArea = Dto(ComponentType.Dropdown, "rowArea");
rowArea.Options = areaDto.Options;
FormFieldDto rowSub = Dto(ComponentType.Dropdown, "rowSub");
rowSub.DependsOn = "rowArea";
rowSub.Options = subDto.Options;
FormDefinitionContractDto rowForm = Form([Dto(ComponentType.Table, "findings", columns: [rowArea, rowSub])]);

SubmissionValidator.Outcome rowOutcome = Submit(rowForm, ("findings", new List<object?>
{
    new Dictionary<string, object?> { ["rowArea"] = "NORTH", ["rowSub"] = "N1" },
    new Dictionary<string, object?> { ["rowArea"] = "NORTH", ["rowSub"] = "S1" }
}));

Check("In a table, each row's choice is checked against that row's parent",
    !rowOutcome.Errors.ContainsKey("findings[0].rowSub") && rowOutcome.Errors.ContainsKey("findings[1].rowSub"),
    string.Join("|", rowOutcome.Errors.Keys));

FormDefinitionContractDto personForm = Form([Dto(ComponentType.User, "responsiblePerson")]);
Guid somebody = Guid.NewGuid();

Check("A User answer must be a person id",
    Submit(personForm, ("responsiblePerson", "Suhas")).Errors.ContainsKey("responsiblePerson"));

Check("A User answer is stored as the canonical id",
    Submit(personForm, ("responsiblePerson", somebody.ToString("D").ToUpperInvariant())).Answers["responsiblePerson"]
        as string == somebody.ToString("D"));

// The override: any pending step, never your own.
Guid filer = Guid.NewGuid();
Guid admin = Guid.NewGuid();

Check("An override holder may decide a pending step that is not theirs",
    WorkflowRules.CanOverride(ApprovalTaskStatus.Pending, filer, admin, viewerHasOverridePermission: true));

Check("...but never their own submission",
    !WorkflowRules.CanOverride(ApprovalTaskStatus.Pending, admin, admin, viewerHasOverridePermission: true));

Check("...and never a step that is not pending",
    !WorkflowRules.CanOverride(ApprovalTaskStatus.Waiting, filer, admin, true)
    && !WorkflowRules.CanOverride(ApprovalTaskStatus.Approved, filer, admin, true));

Check("Without the permission there is no override",
    !WorkflowRules.CanOverride(ApprovalTaskStatus.Pending, filer, admin, viewerHasOverridePermission: false));

Check("The override is in the permission catalogue and the Administrator's grant",
    PermissionCatalog.All.Any(p => p.Code == Permissions.SubmissionApproveAny)
    && Permissions.DefaultRoleGrants[AppRoles.Administrator].Contains(Permissions.SubmissionApproveAny));

// Routing to the person chosen on the form.
WorkflowValidator.Outcome Route(string? fieldName) => WorkflowValidator.Validate(
    new SaveWorkflowStepsRequest
    {
        Steps = [new SaveWorkflowStepRequest
        {
            Sequence = 1, Name = "Owner review", ApproverKind = ApproverKind.FieldUser, ApproverFieldName = fieldName
        }]
    },
    Form([Dto(ComponentType.User, "responsiblePerson"), Dto(ComponentType.Textbox, "notes"),
          Dto(ComponentType.Table, "actions", columns: [Dto(ComponentType.User, "actionOwner")])]));

Check("A step can route to the person chosen in a User field", Route("responsiblePerson").IsValid);
Check("...it must name the field", !Route(null).IsValid);
Check("...and the field must be a User field", !Route("notes").IsValid);
Check("...outside a table, since a column names a person per row", !Route("actionOwner").IsValid);

// ---------------------------------------------------------------------------
// Phase 12A. Choosing the database, and the SQL Server dialect rules applied to
// the model when SQL Server is chosen. (On PostgreSQL none of them run.)

Check("Phase 12A: no Database:Provider means PostgreSQL",
    DatabaseProviders.Normalise(null) == DatabaseProviders.PostgreSql
    && DatabaseProviders.Normalise("  ") == DatabaseProviders.PostgreSql);

Check("...'postgres', 'PostgreSQL' and 'npgsql' all mean PostgreSQL",
    new[] { "postgres", "PostgreSQL", "npgsql" }.All(v => DatabaseProviders.Normalise(v) == DatabaseProviders.PostgreSql));

Check("...'SqlServer', 'SQL Server', 'mssql' and 'AzureSql' all mean SQL Server",
    new[] { "SqlServer", "SQL Server", "mssql", "AzureSql" }.All(v => DatabaseProviders.Normalise(v) == DatabaseProviders.SqlServer));

string? unknownProviderMessage = null;

try
{
    DatabaseProviders.Normalise("mysql");
}
catch (InvalidOperationException e)
{
    unknownProviderMessage = e.Message;
}

Check("...an unknown provider stops startup and says what is allowed",
    unknownProviderMessage is not null
    && unknownProviderMessage.Contains("PostgreSQL", StringComparison.Ordinal)
    && unknownProviderMessage.Contains("SqlServer", StringComparison.Ordinal)
    && unknownProviderMessage.Contains("Oracle", StringComparison.Ordinal),
    unknownProviderMessage);

Check("SQL Server: jsonb becomes nvarchar(max)",
    SqlServerDialect.TryTranslateColumnType("jsonb", out string jsonType) && jsonType == "nvarchar(max)", jsonType);

Check("SQL Server: timestamptz becomes datetimeoffset",
    SqlServerDialect.TryTranslateColumnType("timestamptz", out string timeType) && timeType == "datetimeoffset", timeType);

Check("SQL Server: a column with no configured type is left to SQL Server's default",
    !SqlServerDialect.TryTranslateColumnType(null, out _) && !SqlServerDialect.TryTranslateColumnType("nvarchar(50)", out _));

Check("SQL Server: 'is_deleted = false' becomes '[is_deleted] = 0'",
    SqlServerDialect.TranslateFilter("is_deleted = false") == "[is_deleted] = 0",
    SqlServerDialect.TranslateFilter("is_deleted = false"));

Check("SQL Server: 'is_retired = false' becomes '[is_retired] = 0'",
    SqlServerDialect.TranslateFilter("is_retired = false") == "[is_retired] = 0");

Check("SQL Server: true becomes 1, in any case, beside other comparisons",
    SqlServerDialect.TranslateFilter("is_active = TRUE AND is_deleted=false") == "[is_active] = 1 AND [is_deleted] = 0",
    SqlServerDialect.TranslateFilter("is_active = TRUE AND is_deleted=false"));

Check("SQL Server: a filter with no boolean is untouched",
    SqlServerDialect.TranslateFilter("employee_code IS NOT NULL") == "employee_code IS NOT NULL");

Check("SQL Server: a unique index over a nullable column skips NULL rows (many drafts, no number yet)",
    SqlServerDialect.RequireNotNull("[is_deleted] = 0", ["reference_number"])
        == "[is_deleted] = 0 AND [reference_number] IS NOT NULL",
    SqlServerDialect.RequireNotNull("[is_deleted] = 0", ["reference_number"]));

Check("...but not twice when the filter already says so",
    SqlServerDialect.RequireNotNull("employee_code IS NOT NULL", ["employee_code"]) == "employee_code IS NOT NULL");

Check("...and an OR in the original filter stays grouped",
    SqlServerDialect.RequireNotNull("a = 1 OR b = 1", ["c"]) == "(a = 1 OR b = 1) AND [c] IS NOT NULL");

string oneParentForSqlServer = SqlServerDialect.TranslateCheckConstraint("(form_row_id IS NULL) <> (parent_field_id IS NULL)");

Check("SQL Server: the one-parent check constraint is spelled out without comparing predicates",
    oneParentForSqlServer ==
        "(([form_row_id] IS NULL AND [parent_field_id] IS NOT NULL) OR ([form_row_id] IS NOT NULL AND [parent_field_id] IS NULL))",
    oneParentForSqlServer);

Check("SQL Server: a check constraint with nothing PostgreSQL-only is untouched",
    SqlServerDialect.TranslateCheckConstraint("display_order >= 0") == "display_order >= 0");

SqlServerDialect.CascadeEdge Edge(string id, string principal, string dependent) => new(id, principal, dependent);

// Every key in the model that deletes or nulls its dependents, as configured in
// Persistence/Configurations, AppDbContext and ASP.NET Identity.
SqlServerDialect.CascadeEdge[] modelCascades =
[
    Edge("masters>master_items", "masters", "master_items"),
    Edge("forms>sections", "form_definitions", "form_sections"),
    Edge("sections>rows", "form_sections", "form_rows"),
    Edge("rows>fields", "form_rows", "form_fields"),
    Edge("forms>fields", "form_definitions", "form_fields"),
    Edge("tables>columns", "form_fields", "form_fields"),
    Edge("forms>rules", "form_definitions", "form_rules"),
    Edge("submissions>attachments", "form_submissions", "submission_attachments"),
    Edge("submissions>events", "form_submissions", "submission_events"),
    Edge("submissions>approval_tasks", "form_submissions", "approval_tasks"),
    Edge("workflows>steps", "workflow_definitions", "workflow_steps"),
    Edge("users>manager", "app_users", "app_users"),
    Edge("users>refresh_tokens", "app_users", "refresh_tokens"),
    Edge("users>user_claims", "app_users", "app_user_claims"),
    Edge("users>user_logins", "app_users", "app_user_logins"),
    Edge("users>user_tokens", "app_users", "app_user_tokens"),
    Edge("users>user_roles", "app_users", "app_user_roles"),
    Edge("roles>user_roles", "app_roles", "app_user_roles"),
    Edge("roles>role_claims", "app_roles", "app_role_claims"),
];

IReadOnlySet<string> refusedBySqlServer = SqlServerDialect.FindCascadeConflicts(modelCascades);

Check("SQL Server: exactly the three keys it would refuse stop cascading in the database (form>field shortcut, table>column, user>manager)",
    refusedBySqlServer.SetEquals(["forms>fields", "tables>columns", "users>manager"]),
    string.Join(", ", refusedBySqlServer.Order()));

Check("...form > section > row > field keeps cascading in the database",
    !refusedBySqlServer.Overlaps(["forms>sections", "sections>rows", "rows>fields"]));

Check("...and the choice does not depend on the order the keys are listed in",
    SqlServerDialect.FindCascadeConflicts(Enumerable.Reverse(modelCascades)).SetEquals(refusedBySqlServer));

Check("SQL Server: a diamond (two routes to one table) keeps one route",
    SqlServerDialect.FindCascadeConflicts([Edge("1", "a", "b"), Edge("2", "a", "c"), Edge("3", "b", "d"), Edge("4", "c", "d")]).Count == 1);

Check("SQL Server: a two-table cycle loses one key",
    SqlServerDialect.FindCascadeConflicts([Edge("1", "a", "b"), Edge("2", "b", "a")]).Count == 1);

Check("SQL Server: two cascading keys between the same two tables keep one",
    SqlServerDialect.FindCascadeConflicts([Edge("1", "a", "b"), Edge("2", "a", "b")]).Count == 1);

Check("SQL Server: a plain tree keeps every cascade",
    SqlServerDialect.FindCascadeConflicts([Edge("1", "a", "b"), Edge("2", "a", "c"), Edge("3", "b", "d")]).Count == 0);

// ---------------------------------------------------------------------------
// Phase 12C. The Database page: migration ids and the two database permissions.

MigrationDto phase11 = MigrationNames.Describe("20261008094512_Phase11ModuleFormTabs");

Check("Phase 12C: a migration id gives its date (UTC)",
    phase11.CreatedUtc == new DateTimeOffset(2026, 10, 8, 9, 45, 12, TimeSpan.Zero),
    phase11.CreatedUtc?.ToString("O"));

Check("...and a readable name",
    phase11.Name == "Phase 11 Module Form Tabs", phase11.Name);

Check("...InitialCreate reads as two words",
    MigrationNames.Describe("20260923120000_InitialCreate").Name == "Initial Create");

Check("...an id that is not EF Core's shape is shown as it is, with no date",
    MigrationNames.Describe("manual_fix").Name == "manual_fix" && MigrationNames.Describe("manual_fix").CreatedUtc is null);

Check("The database permissions are in the catalogue under Administration",
    PermissionCatalog.All.Count(p => p.Code is Permissions.SystemDatabaseRead or Permissions.SystemDatabaseManage && p.Group == "Administration") == 2);

Check("...and the Administrator holds both; nobody else does by default",
    Permissions.DefaultRoleGrants[AppRoles.Administrator].Contains(Permissions.SystemDatabaseManage)
    && Permissions.DefaultRoleGrants.Where(g => g.Key != AppRoles.Administrator)
        .All(g => !g.Value.Contains(Permissions.SystemDatabaseRead) && !g.Value.Contains(Permissions.SystemDatabaseManage)));

// ---------------------------------------------------------------------------
// Phase 12D. Oracle: the provider name, the dialect rules applied to the model when
// Oracle is chosen, the EZConnect address, and the compatibility call.

Check("Phase 12D: 'Oracle', 'oracle', 'OracleDB' and 'odp' all mean Oracle",
    new[] { "Oracle", "oracle", "OracleDB", "odp" }.All(v => DatabaseProviders.Normalise(v) == DatabaseProviders.Oracle));

Check("...EF Core's Oracle provider is recognised by its name, and only it",
    DatabaseProviders.IsOracle("Oracle.EntityFrameworkCore")
    && !DatabaseProviders.IsOracle("Npgsql.EntityFrameworkCore.PostgreSQL")
    && !DatabaseProviders.IsOracle("Microsoft.EntityFrameworkCore.SqlServer")
    && !DatabaseProviders.IsOracle(null));

Check("dotnet ef without a connection string: a placeholder of each database's own shape",
    DatabaseProviders.DesignTimeConnectionString(DatabaseProviders.Oracle).Contains("Data Source=localhost:1521/", StringComparison.Ordinal)
    && DatabaseProviders.DesignTimeConnectionString(DatabaseProviders.SqlServer).StartsWith("Server=", StringComparison.Ordinal)
    && DatabaseProviders.DesignTimeConnectionString(DatabaseProviders.PostgreSql).StartsWith("Host=", StringComparison.Ordinal));

Check("Oracle: jsonb becomes NCLOB",
    OracleDialect.TryTranslateColumnType("jsonb", out string oracleJson) && oracleJson == "NCLOB", oracleJson);

Check("Oracle: timestamptz becomes TIMESTAMP WITH TIME ZONE",
    OracleDialect.TryTranslateColumnType("timestamptz", out string oracleTime) && oracleTime == "TIMESTAMP(7) WITH TIME ZONE", oracleTime);

Check("Oracle: any other type is left to the provider",
    !OracleDialect.TryTranslateColumnType("varchar(100)", out _) && !OracleDialect.TryTranslateColumnType(null, out _));

Check("Oracle: text with no length gets 2000, or 450 in a key or index (never NCLOB)",
    OracleDialect.DefaultTextLength(null, false, false) == 2000 && OracleDialect.DefaultTextLength(null, false, true) == 450);

Check("...a length or a type already set is kept",
    OracleDialect.DefaultTextLength(150, false, false) is null && OracleDialect.DefaultTextLength(null, true, false) is null
    && OracleDialect.DefaultTextLength(64, false, true) is null);

string[] submissionColumns = ["id", "reference_number", "is_deleted", "is_retired", "employee_code", "code", "module_id"];

Check("Oracle: 'is_deleted = false' becomes \"is_deleted\" = 0 (a bool is NUMBER(1))",
    OracleDialect.TranslateCondition("is_deleted = false", submissionColumns) == "\"is_deleted\" = 0",
    OracleDialect.TranslateCondition("is_deleted = false", submissionColumns));

Check("...and 'is_retired = TRUE' becomes \"is_retired\" = 1",
    OracleDialect.TranslateCondition("is_retired = TRUE", submissionColumns) == "\"is_retired\" = 1");

Check("...column names are quoted, keywords are not",
    OracleDialect.TranslateCondition("employee_code IS NOT NULL AND is_deleted = false", submissionColumns)
        == "\"employee_code\" IS NOT NULL AND \"is_deleted\" = 0",
    OracleDialect.TranslateCondition("employee_code IS NOT NULL AND is_deleted = false", submissionColumns));

Check("...a name already in quotes is not quoted twice",
    OracleDialect.TranslateCondition("\"is_deleted\" = false", submissionColumns) == "\"is_deleted\" = 0");

Check("...a word that is not a column of the table is left alone",
    OracleDialect.TranslateCondition("code_x = 1", submissionColumns) == "code_x = 1");

Check("...a double quote inside a name is doubled",
    OracleDialect.Quote("a\"b") == "\"a\"\"b\"");

Check("Oracle: 'x IS NOT NULL' on a one-column unique index can simply be dropped",
    OracleDialect.IsOwnNotNullFilter("employee_code IS NOT NULL", ["employee_code"]));

Check("...but not on two columns, where Oracle still indexes a half-NULL key",
    !OracleDialect.IsOwnNotNullFilter("code IS NOT NULL", ["module_id", "code"]));

Check("...and not when it names another column, or says something else",
    !OracleDialect.IsOwnNotNullFilter("code IS NOT NULL", ["employee_code"])
    && !OracleDialect.IsOwnNotNullFilter("is_deleted = false", ["code"]));

Check("Oracle: a filtered unique index becomes a virtual column, NULL for the rows the filter leaves out",
    OracleDialect.WhenActive("\"is_deleted\" = 0", "code") == "CASE WHEN \"is_deleted\" = 0 THEN \"code\" END");

Check("...named after its column, with a number when the name is taken",
    OracleDialect.LiveColumnName("code") == "code_live" && OracleDialect.LiveColumnName("code", 1) == "code_live2");

string oracleCheck = OracleDialect.TranslateCheckConstraint(
    "(form_row_id IS NULL) <> (parent_field_id IS NULL)", ["form_row_id", "parent_field_id"]);

Check("Oracle: the check constraint is spelled out as two cases, with quoted names",
    oracleCheck == "((\"form_row_id\" IS NULL AND \"parent_field_id\" IS NOT NULL) OR (\"form_row_id\" IS NOT NULL AND \"parent_field_id\" IS NULL))",
    oracleCheck);

Check("Oracle: host, port and service name make an EZConnect address",
    OracleDialect.FormatEasyConnect(" dbhost ", "1521", "ORCLPDB1") == "dbhost:1521/ORCLPDB1");

Check("...which reads back into the same three values",
    OracleDialect.TryParseEasyConnect("dbhost:1522/ORCLPDB1", out string ezHost, out string ezPort, out string ezService)
    && ezHost == "dbhost" && ezPort == "1522" && ezService == "ORCLPDB1",
    $"{ezHost} {ezPort} {ezService}");

Check("...'//host/service' takes the default port 1521",
    OracleDialect.TryParseEasyConnect("//dbhost/FREEPDB1", out _, out string defaultPort, out string freeService)
    && defaultPort == "1521" && freeService == "FREEPDB1");

Check("...a TNS alias or a full descriptor is not taken apart",
    !OracleDialect.TryParseEasyConnect("PRODDB", out _, out _, out _)
    && !OracleDialect.TryParseEasyConnect("(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST=db)(PORT=1521))(CONNECT_DATA=(SERVICE_NAME=x)))", out _, out _, out _));

FakeOracleBuilderEnum enumBuilder = new();
OracleCompatibility.UseDatabaseVersion19(enumBuilder);

Check("Oracle: the compatibility is set to 19c through the provider's enum",
    enumBuilder.Received is FakeOracleSQLCompatibility.DatabaseVersion19, enumBuilder.Received?.ToString());

FakeOracleBuilderString stringBuilder = new();
OracleCompatibility.UseDatabaseVersion19(stringBuilder);

Check("...or as \"19\" where the method takes a string",
    stringBuilder.Received as string == "19", stringBuilder.Received?.ToString());

FakeOracleBuilderExtension extensionBuilder = new();
OracleCompatibility.UseDatabaseVersion19(extensionBuilder);

Check("...or through an extension method in the provider's assembly",
    extensionBuilder.Received is FakeOracleSQLCompatibility.DatabaseVersion19, extensionBuilder.Received?.ToString());

string? compatibilityMessage = null;

try
{
    OracleCompatibility.UseDatabaseVersion19(new FakeOracleBuilderNone());
}
catch (InvalidOperationException e)
{
    compatibilityMessage = e.Message;
}

Check("...and a provider without it stops startup, naming the method",
    compatibilityMessage?.Contains("UseOracleSQLCompatibility", StringComparison.Ordinal) == true, compatibilityMessage);

Console.WriteLine();
Console.WriteLine(failures == 0
    ? "ALL CHECKS PASSED"
    : $"{failures} CHECK(S) FAILED");

return failures == 0 ? 0 : 1;

internal sealed class TestEntity : AuditableEntity;

// Phase 12D — stand-ins for Oracle's options builder, for the compatibility checks.
public enum FakeOracleSQLCompatibility { DatabaseVersion19, DatabaseVersion21, DatabaseVersion23 }

public sealed class FakeOracleBuilderEnum
{
    public object? Received { get; private set; }

    public FakeOracleBuilderEnum UseOracleSQLCompatibility(FakeOracleSQLCompatibility version)
    {
        Received = version;
        return this;
    }
}

public sealed class FakeOracleBuilderString
{
    public object? Received { get; private set; }

    public FakeOracleBuilderString UseOracleSQLCompatibility(string version)
    {
        Received = version;
        return this;
    }
}

public sealed class FakeOracleBuilderExtension
{
    public object? Received { get; set; }
}

public static class FakeOracleBuilderExtensions
{
    public static FakeOracleBuilderExtension UseOracleSQLCompatibility(this FakeOracleBuilderExtension builder, FakeOracleSQLCompatibility version)
    {
        builder.Received = version;
        return builder;
    }
}

public sealed class FakeOracleBuilderNone;
