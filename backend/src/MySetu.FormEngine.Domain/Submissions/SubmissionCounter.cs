namespace MySetu.FormEngine.Domain.Submissions;

/// <summary>
/// The running number behind a reference like <c>INCIDENT_REPORT-2026-000042</c>.
/// One row per form per year.
///
/// It is a table rather than a PostgreSQL sequence because a sequence would have to
/// be CREATEd for every form an admin adds — dynamic DDL issued by application code
/// at runtime, which is a thing to avoid on principle and a thing your DBA will ask
/// about on a multi-tenant Azure deployment.
///
/// It is a table rather than <c>SELECT MAX(...) + 1</c> because that is a race: two
/// operators hitting Submit in the same second both read 41 and both write 42. The
/// service increments this row with a single <c>INSERT ... ON CONFLICT DO UPDATE
/// ... RETURNING</c>, which PostgreSQL executes atomically, so the second caller
/// waits for the first and gets 43.
///
/// No audit columns: a counter has no author and is never soft-deleted. It is
/// mapped by hand in the DbContext rather than inheriting a base entity, because
/// its key is the pair, not an id.
/// </summary>
public class SubmissionCounter
{
    public Guid FormId { get; set; }

    public int Year { get; set; }

    /// <summary>The last number handed out. The next submission gets this plus one.</summary>
    public int LastValue { get; set; }
}
