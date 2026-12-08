# Oracle migrations

EF Core migrations are written in one database's SQL, so each database keeps its
own set:

| Database | Migrations live in |
|---|---|
| PostgreSQL (default) | `src/MySetu.FormEngine.Infrastructure/Migrations` |
| SQL Server | `src/MySetu.FormEngine.Migrations.SqlServer/Migrations` |
| Oracle | this project, `Migrations/` |

The model is the same for all three. `OracleConventions` adapts the
PostgreSQL-specific details when the provider is Oracle: jsonb becomes NCLOB, text
with no length (only ASP.NET Identity's) becomes NVARCHAR2(2000), or (450) in a key
or index, text columns allow NULL (Oracle stores '' as NULL), filtered unique
indexes become unique indexes on virtual `*_live` columns, one check constraint is
spelled out, and the same delete rules as SQL Server apply. The SQL is written for Oracle 19c, so the
same migrations run on 19c, 21c and 23ai.

## First time: create the Oracle baseline

From the `backend` folder:

```
dotnet ef migrations add InitialCreate --project src/MySetu.FormEngine.Migrations.Oracle --startup-project src/MySetu.FormEngine.Api -- --Database:Provider=Oracle
```

Everything after the lone `--` goes to the API's configuration, so this builds the
model as Oracle sees it. No Oracle connection is needed to generate it, and no
connection string either: on a machine where Setup has not run, the API gives
`dotnet ef` a placeholder. If it complains about an existing connection string of
another database, add an Oracle-shaped one after the provider:
`--ConnectionStrings:Default="User Id=formengine;Password=x;Data Source=localhost:1521/FREEPDB1"`.

## Every later phase that changes the model

Add the migration once per database, with the same name:

```
dotnet ef migrations add <Name> --project src/MySetu.FormEngine.Infrastructure --startup-project src/MySetu.FormEngine.Api
dotnet ef migrations add <Name> --project src/MySetu.FormEngine.Migrations.SqlServer --startup-project src/MySetu.FormEngine.Api -- --Database:Provider=SqlServer
dotnet ef migrations add <Name> --project src/MySetu.FormEngine.Migrations.Oracle --startup-project src/MySetu.FormEngine.Api -- --Database:Provider=Oracle
```

## Applying them

The API applies pending migrations at startup (`Seed:ApplyMigrationsOnStartup`, on
by default), or from Administration › Database. Oracle does not create the schema:
the DBA creates the user first, and the migrations create the tables in it.

Oracle commits each DDL statement as it runs, so a migration that fails part way is
not rolled back. Take a backup (or a Data Pump export) before applying updates.
