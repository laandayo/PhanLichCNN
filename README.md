# PhanLich

WPF desktop tool targeting .NET 8 for Windows to assign training vehicles to instructors in an existing GPLX SQL Server database.

## Prerequisites

- Windows.
- .NET 8 SDK and Windows Desktop targeting/runtime components.
- Network access from the client to SQL Server. The client connects directly using `Microsoft.Data.SqlClient`.
- A database login with read permissions for discovery/reference data and execute permissions for the schedule procedures when writing is enabled.

## Build and run on Windows

```powershell
dotnet restore PhanLich.sln
dotnet build PhanLich.sln
dotnet test PhanLich.sln
dotnet run --project src/PhanLich/PhanLich.csproj
```

## Implemented

- Connection test, visible database list, read-only schema/foreign-key/identity/procedure signature discovery, and compatibility report.
- Course selection and active teacher/vehicle membership lists.
- Existing course vehicle schedule view.
- `.xlsx` import with required header checks and culture-aware date parsing. Missing `MaKH` can only be filled after explicit confirmation for the selected course.
- Batched reference and existing-schedule reads; local and database overlap validation use the half-open interval rule, so adjacent schedules are allowed.
- Preview with row status/error information and all-or-nothing batch eligibility.
- Confirmed write uses `dbo.LichSD_KhoaHoc_XeTap_Insert`; it does not issue direct application `INSERT` statements.
- Discovery reads the insert procedure definition from `sys.sql_modules`; writing is disabled unless the body is visible and contains the expected explicit begin/commit/rollback and insert structure. A single outer `SERIALIZABLE` transaction then contains the existing procedure calls and inserts on one connection. Its inner `COMMIT` decrements `@@TRANCOUNT`, leaving the outer transaction open. Operation failures request a rollback of the outer transaction. The batch is only reported successful after that outer commit.
- If SQL Server does not confirm rollback or the commit response is lost, the app reports the outcome as unknown and instructs the user to check the database before retrying.
- Before each insert, both live warning procedures are called again with identity value `0`. A warning aborts the batch; the app does not retry automatically.
- Local daily log files omit passwords and connection strings.

## Test status

`ScheduleConflictEngineTests` cover adjacent intervals, partial overlap, contained/enclosing intervals, same start/end, same/different teachers, same/different vehicles, and combined conflicts. They do not require SQL Server.

The current execution environment has no `dotnet`, MSBuild, Visual Studio, or C# compiler, so the solution and tests have not been built or run here. Build/test status must be confirmed on a Windows machine with the prerequisites above.
