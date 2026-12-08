using System.Data;
using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore.Storage;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace MySetu.FormEngine.Infrastructure.Submissions;

/// <summary>
/// Phase 12D — <see cref="SubmissionService"/>'s reference-number allocation in
/// PL/SQL, row for row the same result as the PostgreSQL and SQL Server statements.
///
/// Oracle has no ON CONFLICT, and it cannot lock rows "FOR UPDATE" in a query that
/// uses MAX(). So the block first locks the canonical form row (the oldest form with
/// this code). Every Submit for a form with that code waits there until the one
/// before it commits; then the highest number is read, and the counter is updated,
/// or inserted when it is new. Two people pressing Submit together still get 42 and
/// 43. A form that does not exist gives NULL, reported by the caller exactly as on
/// the other databases.
///
/// Every name is in double quotes: the tables and columns are lower case, which
/// Oracle only finds when quoted.
/// </summary>
internal static class OracleSequence
{
    private const string Sql = """
        DECLARE
            v_code      "form_definitions"."code"%TYPE;
            v_canonical "form_definitions"."id"%TYPE;
            v_top       NUMBER;
            v_next      NUMBER;
        BEGIN
            SELECT "code" INTO v_code FROM "form_definitions" WHERE "id" = :formId;

            SELECT "id" INTO v_canonical FROM (
                SELECT "id" FROM "form_definitions" WHERE "code" = v_code ORDER BY "created_at_utc", "id"
            ) WHERE ROWNUM = 1;

            SELECT "id" INTO v_canonical FROM "form_definitions" WHERE "id" = v_canonical FOR UPDATE;

            SELECT NVL(MAX(c."last_value"), 0) INTO v_top
              FROM "submission_counters" c
              JOIN "form_definitions" f ON f."id" = c."form_id"
             WHERE f."code" = v_code AND c."year" = :year;

            UPDATE "submission_counters"
               SET "last_value" = GREATEST("last_value", v_top) + 1
             WHERE "form_id" = v_canonical AND "year" = :year
            RETURNING "last_value" INTO v_next;

            IF SQL%ROWCOUNT = 0 THEN
                v_next := v_top + 1;
                INSERT INTO "submission_counters" ("form_id", "year", "last_value")
                VALUES (v_canonical, :year, v_next);
            END IF;

            :next := v_next;
        EXCEPTION
            WHEN NO_DATA_FOUND THEN
                :next := NULL;
        END;
        """;

    /// <summary>
    /// Runs the block on a command already enlisted in the caller's transaction. The
    /// form id is bound with EF Core's own Guid mapping, so it is stored exactly the
    /// way EF Core stores every other Guid on Oracle (RAW(16)).
    /// </summary>
    public static async Task<int?> ExecuteAsync(
        DbCommand command, RelationalTypeMapping guidMapping, Guid formId, int year, CancellationToken ct)
    {
        // PL/SQL is happiest with plain line feeds, whatever the source file uses.
        command.CommandText = Sql.ReplaceLineEndings("\n");

        // ODP.NET binds by position unless told otherwise; :year appears three times.
        if (command is OracleCommand oracle)
        {
            oracle.BindByName = true;
        }

        command.Parameters.Add(guidMapping.CreateParameter(command, "formId", formId));

        DbParameter yearParameter = command.CreateParameter();
        yearParameter.ParameterName = "year";
        yearParameter.DbType = DbType.Int32;
        yearParameter.Value = year;
        command.Parameters.Add(yearParameter);

        DbParameter next = command.CreateParameter();
        next.ParameterName = "next";
        next.DbType = DbType.Int32;
        next.Direction = ParameterDirection.Output;
        command.Parameters.Add(next);

        await command.ExecuteNonQueryAsync(ct);

        return next.Value switch
        {
            null or DBNull => null,
            OracleDecimal { IsNull: true } => null,
            OracleDecimal value => (int)value.Value,
            object value => Convert.ToInt32(value, CultureInfo.InvariantCulture)
        };
    }
}
