# SQL Server migrations

EF Core migrations are written in one database's SQL, so each database keeps its
own set:

| Database | Migrations live in |
|---|---|
| PostgreSQL (default) | `src/MySetu.FormEngine.Infrastructure/Migrations` (unchanged) |
| SQL Server | this project, `Migrations/` |

The model is the same for both. `ProviderConventions` adapts the few
PostgreSQL-specific details (jsonb, `is_deleted = false` filters, one check
constraint, cascade paths SQL Server refuses) when the provider is SQL Server.

## First time: create the SQL Server baseline

From the `backend` folder:

```
dotnet ef migrations add InitialCreate --project src/MySetu.FormEngine.Migrations.SqlServer --startup-project src/MySetu.FormEngine.Api -- --Database:Provider=SqlServer
```

Everything after the lone `--` goes to the API's configuration, so this builds the
model as SQL Server sees it. No SQL Server connection is needed to generate it. If
it ever complains about the connection string, add a SQL Server-shaped one after
the provider: `--ConnectionStrings:Default="Server=.;Database=formengine;Trusted_Connection=True"`.

## Every later phase that changes the model

Add the migration once per database, with the same name:

```
dotnet ef migrations add <Name> --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet ef migrations add <Name> --project src/MySetu.FormEngine.Migrations.SqlServer --startup-project src/MySetu.FormEngine.Api -- --Database:Provider=SqlServer
```

## Applying them

The API applies pending migrations at startup (`Seed:ApplyMigrationsOnStartup`,
on by default) for whichever database `Database:Provider` selects. SQL Server
creates the database itself if the login has the right to.
