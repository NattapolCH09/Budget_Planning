# AGENTS.md — Budget.Tips-Test

> **Purpose:** Context file for Codex. Read this **first** before any work in this repo.
> **Scope:** Migrating a legacy Oracle PL/SQL batch system (`PKG_BUDGET_SMARTREP_*`) into an ASP.NET Core MVC web application, while adding a new approval workflow on top.
> **Last verified against database:** 2026-06-19
>
> **⚠ Drift notice:** Module-status rows below were last fully reconciled on 2026-05-08. The authoritative live snapshot is **CLAUDE.md** § 7 (kept in lock-step with the working tree). Trust CLAUDE.md when the two disagree; the rows here are mirrored only for high-signal changes (autosave, write-path status, overview sort).

---

## 1. Project Overview

`Budget.Tips-Test` is an internal budget management web app for the organization. It replaces a legacy batch job that imported Excel files into Oracle through PL/SQL packages. The new web app keeps the data pipeline (read paths) intact while adding a fresh approval workflow on top.

**Two distinct concerns coexist in this codebase:**

1. **Legacy data pipeline** — Budget / Actual / Adjust / Forecast / Asset / Contract data flow:
   `Excel upload → STG table → Validate → Mapping → Master/Detail tables`.
   Driven by Oracle PL/SQL procedures in three packages: `PKG_BUDGET_SMARTREP_MANAGE`, `PKG_BUDGET_SMARTREP_EXPORT`, `PKG_BUDGET_SMARTREP_PERMISSION`.
2. **New approval workflow** — `BudgetRequest` with 8 statuses (Draft → Pending → Approved/Rejected/etc.). **Does not exist in the legacy system.** Pure C# domain logic, no PL/SQL involvement.

These two concerns share the same database but have **separate** repositories, controllers, and view models. Do not mix them.

---

## 2. Architecture

Clean Architecture, 4 projects:

```
Budget.Tips.Domain          ← Pure domain. Zero dependencies. No EF, no Oracle, no MediatR.
Budget.Tips.Application     ← MediatR CQRS handlers, queries, view models, abstractions.
Budget.Tips.Infrastructure  ← Oracle data access, AD, EPPlus, background jobs.
Budget.Tips.Presentation    ← ASP.NET Core MVC host (Controllers, Razor Views, DI wiring).
```

**Dependency direction is strict and one-way:**
`Presentation → Application → Domain` and `Infrastructure → Application → Domain`.
Domain references nothing. Application references only Domain. Presentation and Infrastructure both reference Application + Domain. **Never** take a shortcut from Presentation to Infrastructure or from Domain outward.

**Patterns in use (do not introduce competing patterns):**

- **MediatR CQRS** — every controller action that reads or writes data dispatches a `Query` or `Command` through `IMediator`. No direct repository calls from controllers.
- **Repository pattern** — all data access lives in `Budget.Tips.Infrastructure/Persistence/Repositories/{Domain}/`. Repositories implement abstractions declared in `Budget.Tips.Application/Abstractions/`.
- **AutoMapper** — used in Presentation layer for ViewModel ↔ Domain mapping. Profiles registered in `WebServiceRegistration.cs`.
- **No EF Core.** This project uses **raw `OracleConnection` + `OracleCommand` + RefCursor output parameters**. The reference implementation is `ConsolBauReportRepository` in `Budget.Tips.Infrastructure/Persistence/Repositories/Report/`. Follow this pattern when wiring any new Oracle access.

---

## 3. Tech Stack & Dependencies

| Layer          | Package                                            | Version |
| -------------- | -------------------------------------------------- | ------- |
| Presentation   | `AutoMapper`                                       | 15.0.1  |
| Presentation   | `Microsoft.AspNetCore.Authentication.Negotiate`    | 8.0.19  |
| Application    | `MediatR`                                          | 13.0.0  |
| Application    | `MediatR.Extensions.Microsoft.DependencyInjection` | 10.0.0  |
| Infrastructure | `Oracle.ManagedDataAccess.Core`                    | 23.8.0  |
| Infrastructure | `EPPlus`                                           | 7.7.2   |
| Infrastructure | `System.DirectoryServices` / `.AccountManagement`  | 9.0.8   |

**Database:** Oracle 11g.

**Do not add:** Dapper, EF Core, Newtonsoft.Json (use `System.Text.Json`), MiniProfiler, Serilog (built-in `ILogger` is fine), or any new auth packages. Discuss before adding any new dependency.

---

## 4. Database Boundary — STRICT

**The user owns the database. Codex never touches the database.**

This means:

- ❌ **Never** generate any DDL: `CREATE TABLE`, `ALTER TABLE`, `DROP TABLE`, `CREATE INDEX`, `CREATE SEQUENCE`, `CREATE OR REPLACE PACKAGE`, `CREATE TRIGGER`, etc.
- ❌ **Never** generate migration scripts, schema diff scripts, or seed data scripts.
- ❌ **Never** create `.sql` files anywhere in this repo.
- ❌ **Never** suggest schema changes inline ("you should add a column for X", "this would be cleaner with an index"). If C# code needs a field that does not exist in the schema, **stop and ask the user** — do not write code that assumes the column exists.
- ❌ **Never** insert into or modify `*_LOG` tables — they are trigger-managed.
- ✅ **Do** call existing stored procedures from C# repositories.
- ✅ **Do** read column metadata from `docs/SCHEMA_REFERENCE.md` (the source of truth for what columns exist).
- ✅ **Do** ask the user to run a SELECT query if you need to verify schema reality that the reference doesn't cover.

**The database has 32 tables, 5 primary keys, zero foreign keys, zero check constraints.** All cross-table relationships and value validation are application responsibility.

---

## 5. Database Schema — See `docs/SCHEMA_REFERENCE.md`

The full schema reference is in **`docs/SCHEMA_REFERENCE.md`**. Read that file before writing any code that touches Oracle.

Quick orientation:

| Group | Tables | Key facts |
|---|---|---|
| **Master** | `ACCOUNT`, `DEPARTMENT`, `PROJECT`, `USER`, `ROLEDEPT`, `DEPT_MAP`, `DEPT_MAP_DTL`, `BUDGET_DEPARTMENT_MAPPING` | Have PKs (mostly composite). `DEPT_MAP*` is the only group with full audit columns. |
| **Fact / Detail** | `BUDGETDETAIL`, `ACTUALDETAIL`, `ADJUSTDETAIL`, `FORECASTDETAIL`, `ASSETDETAIL`, `CONTRACTDETAIL` | Only `ACTUALDETAIL` has a declared PK. Others rely on application logic. `FORECASTDETAIL` has 392K rows — paging required. |
| **Staging (TMP)** | 9 tables ending in `_TMP` + `STG` + `VALIDATE` | **Truncated before each upload.** Concurrent uploads from different users will corrupt each other — must serialize. |
| **File / Log** | `FILE_INFO`, `FILE_INFO_LOG`, `EXPORT_LOG` | `FILE_INFO_LOG` is populated by explicit proc call (`SP_INSERT_FILE_INFO_LOG`), not a trigger. |
| **Audit (trigger-managed)** | `ACCOUNT_LOG`, `DEPARTMENT_LOG`, `PROJECT_LOG`, `USER_LOG`, `ROLEDEPT_LOG` | **Read-only from C#. Never INSERT/UPDATE/DELETE.** |

**Critical schema gotchas (full list in SCHEMA_REFERENCE.md):**

- `DEPARTMENT_CODE` is `VARCHAR2(50)` in master/budget tables but `VARCHAR2(20)` in forecast/asset/contract. Trim before joining.
- `ACCOUNT_CODE` has the same length inconsistency.
- `FILE_ID` is sometimes `NUMBER` (unbounded), sometimes `NUMBER(10,0)`. Use `long` (Int64) in C# everywhere.
- `EMAIL VARCHAR2(50)` is short — corporate emails can exceed this.
- `CONTRACT_TMP.CONTRACT_SUB_TYPE` is `VARCHAR2(255)` but main is `VARCHAR2(500)` — truncation risk on promote.
- `USER_TMP` and `ROLEDEPT_TMP` are missing `EFFECTIVE_DATE`/`CURRENT_FLAG` columns — C# must add them on promote.

---

## 5.1 Department Identity Model — IMPORTANT

Department identity in this system uses **two-layer keys**. Misunderstanding this will cause data corruption. Read carefully before touching any Department/Project code.

### The model

```
MAP_ID  (long)            ← STABLE IDENTITY — never changes for the life of a department
  │                          Stored in BUDGET_SMARTREP_DEPT_MAP (header)
  │
  └── DEPT_CODE (string)  ← WORKING CODE — can change over time
                             A single MAP_ID can have MANY DEPT_CODEs:
                             Stored in BUDGET_SMARTREP_DEPT_MAP_DTL (detail)
```

**Example — MAP_ID=9 "ฝ่ายช่องทางพันธมิตรธุรกิจ":**

```
MAP_ID = 9                         (identity, permanent)
  ├── DEPT_CODE = GBMAB001         (used 2567)
  ├── DEPT_CODE = CMOMN001         (used 2567-2569)
  ├── DEPT_CODE = CMOMN002         (used 2567-2568)
  ├── DEPT_CODE = CMOMN003         (used 2569)
  └── DEPT_CODE = BPMN001          (new, 2570+)
```

All five DEPT_CODEs belong to the same department. Reorgs change the code, not the identity.

### Two business rules

**Rule 1 — Aggregation (UI viewing, dashboards, search):**
- Group/key by `MAP_ID`
- A user viewing "ฝ่ายช่องทางพันธมิตรธุรกิจ" sees data from all 5 DEPT_CODEs together
- Use `MAP_NAME` as the display name (canonical, current)

**Rule 2 — Export reports (audit trail, point-in-time):**
- Display the `DEPT_CODE` as recorded at the time (preserve the row's `DEPARTMENT_CODE` value)
- Use the **current** `MAP_NAME` as the department name (schema does not track historical names — see "Known limitation" below)
- 2567 row shows `GBMAB001` + current name; 2570 row shows `BPMN001` + same current name

### Fact tables store DEPT_CODE, not MAP_ID

Every fact table (`BUDGETDETAIL`, `ACTUALDETAIL`, `ADJUSTDETAIL`, `FORECASTDETAIL`, `ASSETDETAIL`, `CONTRACTDETAIL`) has `DEPARTMENT_CODE VARCHAR2(20/50)` — the DEPT_CODE at insert time. **None has a `MAP_ID` column.**

To go from a fact row to its MAP_ID:
```
fact.DEPARTMENT_CODE → DEPT_MAP_DTL.DEPT_CODE → DEPT_MAP_DTL.MAP_ID
```

To go from a MAP_ID to all DEPT_CODEs ever used:
```
DEPT_MAP.MAP_ID → DEPT_MAP_DTL (all rows for that MAP_ID)
```

### The view to use

The user has created `VW_BUDGET_SR_DEPARTMENT_LIST` for the active-department dropdown:

```
MAP_ID  DEPARTMENT_NAME    IS_ACTIVE  CURRENT_DEPT_CODES                     DEPT_CODE_COUNT
1       Dummy              1          Dummy                                  1
9       ฝ่ายช่องทาง...      1          CMOMN001,CMOMN002,CMOMN003,GBMAB001     4
```

- `CURRENT_DEPT_CODES` is comma-separated. In C#, split on `,` to get the list.
- Returns 68 active departments (one row per active MAP_ID).
- For all dropdown / list scenarios in the new web app, **use this view**, not `BUDGET_SMARTREP_DEPARTMENT` directly.

### Rules for C# code

1. **API/DTO contracts:** Department selection in the web app uses `MapId` (long) as the value. Never expose `DEPT_CODE` as the primary identifier in new endpoints.
2. **Querying fact tables by department:** Resolve `MapId → DEPT_CODE list` first, then `WHERE DEPARTMENT_CODE IN (...)`. Do not query fact tables by `MAP_ID` directly — that column does not exist.
3. **Writing fact tables (new budget rows):** Pick the current active DEPT_CODE for the chosen MAP_ID. If multiple are active, the user-facing flow must decide — surface this to the user, do not pick silently.
4. **Display names:** Always use `MAP_NAME` from `DEPT_MAP` or `DEPARTMENT_NAME` from `VW_BUDGET_SR_DEPARTMENT_LIST`. Do not use `BUDGET_SMARTREP_DEPARTMENT.DEPARTMENT_NAME` for the canonical display name — it is the per-code legacy name, not the per-identity name.
5. **`Dummy` is real.** MAP_ID=1, MAP_NAME="Dummy", DEPT_CODE="Dummy" is a system row used by the legacy PKG (see Section 6.4, department remap `ACC` → `Dummy`, `PTP` → `Dummy`). It is not test data and must not be filtered out unless the use case explicitly excludes it.

### Known limitation accepted in this phase

The schema does not store the **department name as it was at the time of the data**. `MAP_NAME` and `DEPT_MAP_DTL` only carry current names. Export reports therefore display the **current** name on every historical row, even if the department was renamed since.

This is an accepted trade-off. If the business later requires historical names, the schema will need new columns (out of scope for the web app — DBA decision). Do not work around this by inventing snapshot logic in C# — the data does not exist.

### Adding a new department — Case A vs Case B (out of scope for now)

Department CRUD is **not yet implemented**. When it is, the UI must distinguish:

- **Case A — Brand new department:** create new `MAP_ID` + new `DEPT_CODE`
- **Case B — Reorg of existing department:** keep `MAP_ID`, add new `DEPT_CODE` to the existing `DEPT_MAP_DTL` (optionally close the old one via `EFFECTIVE_END_DATE` + `CURRENT_FLAG=0`)

Do not implement Department CRUD without explicit design approval — silently picking Case A when the user means Case B (or vice versa) corrupts the identity model permanently.

---

## 6. Legacy PKG Reference

The legacy system is defined by three Oracle packages. Migration strategy is **Hybrid**: read paths reuse existing procedures; write paths are reimplemented in C# (to avoid the dynamic SQL injection risk in the original PKG and to make logic testable).

### 6.1 `PKG_BUDGET_SMARTREP_PERMISSION` — User & Role

| Procedure                    | Purpose                                | Migration target          |
| ---------------------------- | -------------------------------------- | ------------------------- |
| `SP_SEARCH_BUDGET_USER`      | Search users by id/name/email          | **Reuse via repo** (read) |
| `UPSERT_USER`                | Insert/update user                     | **Rewrite in C#** (write) |
| `UPSERT_ROLEDEPT`            | Insert/update user↔dept role mapping   | **Rewrite in C#** (write) |
| `SEARCH_FILTER`              | Generic dropdown lookup                | Reuse via repo (read)     |
| `SEARCH_FILTER_WITH_PARAM`   | Filtered dropdown lookup               | Reuse via repo (read)     |
| `VALIDATE_USER_ID`           | Validate user existence                | Reuse via repo (read)     |

### 6.2 `PKG_BUDGET_SMARTREP_EXPORT` — Reporting & Export

| Procedure                     | Purpose                                              | Migration target |
| ----------------------------- | ---------------------------------------------------- | ---------------- |
| `PROJECT_GENARAL_PROPERTY`    | Multi-year pivot: Budget vs Actual + monthly columns | Reuse via repo (read). **Risk:** uses string concatenation for `p_department_code`/`p_project_code`. Sanitize inputs at the C# call site even though the proc is reused. |
| `PROJECT_EXPENSES`            | Same shape, expense accounts                         | Reuse via repo (read). Same sanitization note. |
| `GET_PROJECT_FILE_NAME`       | Build export filename per project                    | Reuse via repo (read) |
| `GET_DEPARTMENT_BY_USERNAME`  | List departments visible to a user                   | Reuse via repo (read) |
| `GET_PERIOD_YEAR`             | Distinct period years dropdown                       | Reuse via repo (read) |
| `INSERT_EXPORT_LOG`           | Audit log on export                                  | **Rewrite in C#** (write) |

### 6.3 `PKG_BUDGET_SMARTREP_MANAGE` — Upload Pipeline

The upload pipeline is the legacy batch job. **Read paths reuse procedures; write paths are reimplemented in C#.**

**Read procedures (reuse):**
`SP_PERMISSION_ROLEDEPT_BUDGET`, `SP_GET_DEPT_FORM_PRO_CODE`, `SP_CHECK_VALIDATE`, `SP_CHECK_MASTERKEY_VALIDATE`, `sp_search_budget_data`, `BAU_ASSET_SUMMARY`, `PROJECT_ASSET_SUMMARY`, `GET_ALL_DEPT`, `GET_ALL_ACC`, `GET_ALL_PROJECT`, `GET_BUDGET_DATA`, `GET_ACTUAL_DATA`, `GET_ASSET_DATA`, `GET_CONTRACT_DATA`, `SP_VALIDATE_ENTRY`, `SELCET_MAX_SEQ` (note typo: SELCET, not SELECT — preserve exactly).

**Write procedures (reimplement in C#):**
`SP_TRUNCATE_TABLE`, `SP_BUDGET_SMARTREP_MAPPING`, `SP_INSERT_BUDGET_DATA`, `SP_INSERT_ACTUAL_DATA`, `SP_INSERT_ADJUST_DATA`, `SP_INSERT_FORECAST_DATA`, `SP_INSERT_ASSET_DATA`, `SP_INSERT_CONTRACT_DATA`, `UPDATE_FLAG_SMARTREP_STG`, `EXEC_SP_BUDGET_SMARTREP`, `UPSERT_MASTER_KEY`, `SP_INSERT_FILE_INFO_LOG`, `SP_BUDGET_REMOVE_FILE_ID`.

### 6.4 Constants embedded in PKG (treat as enums in C#)

| Constant | Values | Notes |
|---|---|---|
| `TYPE_CODE` | `KEY`, `ACCOUNT`, `BUDGET`, `ACTUAL`, `ADJUST`, `FORECAST`, `MAPPING` | Discriminator on STG and FILE_INFO |
| `FORECAST_TYPE` | `0`, `1`, `2`, `3` | 0 = base year, 1..3 = Y+1..Y+3 |
| `CURRENT_FLAG` | `0`, `1` | 0 = archived, 1 = active |
| `BUDGET_TYPE` | `BAU`, project codes | `BAU` = Business As Usual |
| Department remap | `ACC` → `Dummy`, `PTP` → `Dummy` | Legacy quirk in Actual flow only — preserve exactly |

**These are not enforced by check constraints in the database.** C# must validate before insert.

### 6.5 Suggested repository grouping

Do not create one repository per stored procedure. Group by domain concern:

```
Budget.Tips.Infrastructure/Persistence/Repositories/
├── Budget/
│   ├── BudgetUploadRepository.cs       ← STG, mapping, file-info, validate procs
│   ├── BudgetMasterDataRepository.cs   ← Account, Project, Department, dept-mapping reads
│   ├── BudgetReadRepository.cs         ← GET_BUDGET_DATA, GET_ACTUAL_DATA, GET_ASSET_DATA, GET_CONTRACT_DATA
│   └── BudgetExportRepository.cs       ← PROJECT_GENARAL_PROPERTY, PROJECT_EXPENSES, INSERT_EXPORT_LOG
├── Permission/
│   └── UserPermissionRepository.cs     ← user search, role-dept upsert, user upsert, validate
└── Report/                              ← (already exists) Consol BAU/Project reports
```

---

## 7. Current Module Status

| Module                   | State                | Notes |
| ------------------------ | -------------------- | ----- |
| Budget list / detail     | **Real Oracle**      | `IBudgetRequestRepository` → `OracleBudgetRequestRepository`. `InMemoryBudgetRequestRepository` still on disk but unregistered. (See CLAUDE.md §7 for the full note.) |
| Budget accounts          | **Real Oracle**      | `OracleBudgetAccountRepository` → `PKG_BUDGET_SMARTREP_MANAGE.GET_ALL_ACC`. 109 rows. `MockBudgetAccountRepository` still on disk but unregistered. |
| Budget departments       | **Real Oracle**      | `OracleBudgetDepartmentRepository` → `VW_BUDGET_SR_DEPARTMENT_LIST` (view, not stored proc). 68 rows. Returns `MapId` as identity per §5.1. |
| Budget projects          | **Real Oracle**      | `OracleBudgetProjectRepository` → `PKG_BUDGET_SMARTREP_MANAGE.GET_PROJECT_BY_YEAR_WEBAPP`. Cascading: Dept → FY → BudgetType → Project. View `VW_BUDGET_SR_PROJECT_BY_YEAR` derives BUDGET_TYPE from PROJECT_CODE (BAU→BAU, else→Project) because FORECASTDETAIL orphan rows do not match project master. |
| Budget fiscal years      | **Real Oracle**      | `BudgetController.GetMetadataAsync` computes `DateTime.Now.Year +/- range` (CE). Display as พ.ศ. (+543) in Razor views. Backend always receives/stores CE. |
| Budget Step 2 main grid  | **Real Oracle**      | `OracleBudgetWizardRepository` → `PKG_BUDGET_SMARTREP_MANAGE.GET_BUDGET_DETAIL_WEBAPP`. Returns 3 RefCursors (main/brain/asset). Main: 109 accounts x 12 months x 6 cols (BUDGET_Y0, ACTUAL_Y0, FORECAST_Y0-Y3). Brain/Asset panels still show mock — Phase 2C. |
| Budget create / edit     | **Real Oracle (write)** | Save Draft / Submit via `POST /api/budget/save` (`BudgetRequestApiController.Save` → `SaveBudgetRequestCommand` → `OracleBudgetRequestRepository.CreateAsync`/`UpdateAsync`; upsert by MapId+FY+BudgetType+ProjectCode). P2 encoding: `PERIOD_YEAR = FiscalYear − 1 + FORECAST_TYPE`. Brain lines persist `CONTRACT_TYPE` + `ITEM_SEQ`. **Autosave (Phase 1+2)** on Step 2 + brain/asset modals, 3 s trailing debounce, `Ctrl+S` triggers manual save, indicator pill top-right (pending/saving/saved/failed), localStorage backup (`btAutosaveBackup_v1`), Step-2 footer adds `#btnSaveDraftStep2`, Step-1 back uses `btSmartBack()`. Status whitelist on `/api/budget/save`: `"Draft"` \| `"Editing"` \| `"Pending"` — Edit page sends `Editing` so rows in Pending/Revise/Editing/Fail don't get downgraded; `btDraftStatus()` in `wizard.js` picks the right one based on `window._editPayload.mapId`. |
| Send for approval        | **Real Oracle (write)** | `BudgetReviewActionHandler` drives status transitions + FORECASTDETAIL/ASSETDETAIL promotion + approved-snapshot through `OracleBudgetDetailRepository` on "confirm". See CLAUDE.md §7 for the full action table. |
| Consol-BAU report        | **Real Oracle**      | Reference implementation for the Oracle pattern — study this when adding new Oracle code |
| Consol-Project report    | **Real Oracle**      | Same pattern as BAU |
| Report progress tracking | **In-memory**        | `InMemoryReportProgressReporter` singleton — fails in web-garden / multi-server |
| AD user lookup           | **Real AD**          | `AdUserResolver` via `System.DirectoryServices` |
| Department / Project / User Permissions / Monitoring | **Real Oracle** | Wired via `ISender` to Oracle repos. ⚠ User Permissions is DBA-blocked (`USER.ROLE` column + `SEQ_BSREP_USER` sequence don't exist yet — throws `ORA-00904`). See CLAUDE.md §7 for detail. |
| Settings (landing) / UserRoles / Auditor Permissions | **Shells only** | No `ISender`/`IMediator` — bare `return View()`. |

When asked to "implement X," first check this table to know whether you're replacing mock code or building from scratch.

**Known follow-ups from recent changes:**

1. ~~`BudgetRequestApiController.Get` filter accepts `department` as a string name but the dropdown in `Index.cshtml` now emits `MapId` (long). Filter is currently broken — will not match any record until backend accepts `mapId` and resolves it to a DEPT_CODE list before querying.~~ ✅ **Fixed:** `BudgetRequest.DepartmentMapId` added; filter wired end-to-end through `GetBudgetRequestsQuery` → `IBudgetRequestRepository.GetAsync(... long? departmentMapId, ...)`. Mock records have `null` value and return 0 results when filtered — expected until real Oracle persistence lands.
2. `MockBudgetDetailRepository.BuildOpexTable` still uses `BudgetAccount.Group` for grouping. New `MisRepAlsCode` field is available but unused. Not a defect; flag for future Opex redesign.
3. AutoMapper is referenced as a NuGet package but has zero `Profile` classes and no `IMapper` consumers in the codebase. Consider removing from `.csproj` if not planned for use.
4. ~~**POST endpoint for Create budget does not exist.**~~ ✅ Fixed — `POST /api/budget/save` lands the wizard payload (see Budget create / edit row above).
5. **`BudgetRequestVm` does not surface `DepartmentMapId`.** List table renders `Center` (free-form label). When real Oracle records appear, consider adding `DepartmentMapId` or a resolved `DepartmentName` to the VM for display.
6. **Autosave write-frequency side effects — gate with `IsAutosave`.** Every `saveBudget` tick (a) bumps `BUDGET_SMARTREP_BUDGET_REQUEST.REVISION_COUNT + 1` and (b) writes a `BUDGET_SMARTREP_REQ_HISTORY` row. With autosave on a 3 s debounce, a session is now 10–50 saves → REVISION_COUNT semantic drifts and REQ_HISTORY bloats. Add an `IsAutosave` flag to `SaveBudgetRequestCommand`; in `OracleBudgetRequestRepository.UpdateAsync` skip the increment and the `InsertHistoryAsync` call when true. **No DDL.**
7. **Budget Overview list sort order is custom-ranked.** `GetBudgetOverviewHandler` step 6 sorts by `StatusRank` (Waiting=0 → Editing=1 → Draft=2 → To Account=3 → Approved=4 → Rejected=5), then BAU before Project, then **trailing-digit number of ProjectCode** ascending (`"CEO27001" → 27001`, `"NA21001" → 21001` ⇒ NA21001 sorts first), then dept name as a tiebreaker. Do not switch back to a plain dept-name + lex sort.

---

## 7.1 Oracle Implementation Lessons Learned

Hard-won lessons from Phase 2A/2B. Read before writing any Oracle infrastructure code.

**L1 — Multi-RefCursor: NEVER use NextResult()**

Oracle returns each RefCursor via a separate OUT parameter, not as a multi-result-set stream.
`OracleDataReader.NextResult()` throws `ORA-50045: Invalid operation on a closed object`.

Correct pattern:
```csharp
cmd.ExecuteNonQuery();   // NOT ExecuteReader
var mainCursor = (OracleRefCursor)cmd.Parameters["p_main_result"].Value;
using var reader = mainCursor.GetDataReader();
var dt = new DataTable();
dt.Load(reader);
```

**L2 - Column names: DB is source of truth**

C# MapRow must use the EXACT alias from the stored proc SELECT, not assumed short names.
Example: proc uses BUDGET_Y0 not BUDGET; FORECAST_Y0 not F0.
Always cross-reference against SCHEMA_REFERENCE.md or ask user to verify the proc body.

**L3 - BindByName on multi-param procs**

For procs with 6+ parameters, set cmd.BindByName = true to bind by name instead of position.
Positional binding on Dictionary<string, object?> is fragile -- iteration order is an
implementation detail, not a language guarantee.

**L4 - Budget = 0 is not a bug for future years**

BUDGETDETAIL only contains approved budget (historical). FORECASTDETAIL contains plans.
A year with Forecast data but Budget=0 is correct: budget has not been approved yet.
Do not confuse no data with missing data -- verify with a COUNT query first.

**L5 - VW_BUDGET_SR_PROJECT_BY_YEAR BUDGET_TYPE derivation**

FORECASTDETAIL has 98% orphan rows (no match in BUDGET_SMARTREP_PROJECT master).
BUDGET_TYPE must be derived from PROJECT_CODE directly:
  PROJECT_CODE = BAU  => BUDGET_TYPE = BAU
  anything else       => BUDGET_TYPE = Project
Do NOT rely on a LEFT JOIN to project master for BUDGET_TYPE -- it will be NULL for orphans.

---

## 8. Known Issues & Constraints

These are tracked separately from feature work. Do not silently fix them as part of an unrelated task — call them out and ask.

1. **Oracle credentials in plain `appsettings.json`** (`ConnectionStrings:Oracle`). Production secret store TBD.
2. **`ReportJobService` uses fire-and-forget `Task.Run`** + an in-memory progress dictionary. Will not work behind multiple IIS app pool instances. Migration path: pull progress into a shared store (DB or distributed cache) before scaling out.
3. **Fiscal year and department metadata are hardcoded** in `BudgetController` (lines 16, 54). Marked as TODO. Wait for a fiscal-calendar service before rewiring — do not invent one.
4. **Thai text encoding in legacy PKG** — string literals like `'ทรัพย์สินที่ไป'` appear as TIS-620 / CP874 byte sequences in the source files. The Oracle DB charset must match. When echoing these strings from C#, use the canonical UTF-8 form (the user verifies NLS settings on the DB side).
5. **`SP_TRUNCATE_TABLE` accepts a table name** but uses an `IF/ELSIF` whitelist internally. **Never** call it with a name from user input that hasn't been validated against the same whitelist on the C# side.
6. **Concurrent uploads to `_TMP` tables** — the legacy procs `TRUNCATE` staging tables before each load. Two users uploading at the same time will corrupt each other's data. The web app **must** serialize uploads (queue, lock, or per-user staging) — discuss before implementing upload endpoints.
7. **No FK / no check constraints** — application is solely responsible for referential integrity and value validation. Oracle does not catch bad data.
8. **`*_LOG` tables are populated by triggers** that aren't part of any PKG file we have. C# must not insert into them; reads are fine for audit history views.

---

## 9. Coding Conventions

### 9.1 Naming

- **Domain entities**: `BudgetRequest`, `BudgetItem`, `BudgetAccount` — singular, PascalCase, no `Entity` suffix.
- **ViewModels**: `BudgetIndexVm`, `CreateBudgetVm` — `Vm` suffix, in `Application/ViewModels/{Module}/`.
- **DTOs**: `BudgetItemDto` — `Dto` suffix, in `Domain/DTOs/`.
- **Queries**: `GetBudgetIndexQuery`, `GetBudgetDetailQuery` — `Query` suffix, in `Application/Queries/{Module}/`.
- **Commands**: `SendBudgetCommand`, `SaveBudgetCommand` — `Command` suffix.
- **Handlers**: `GetBudgetIndexQueryHandler`, `SendBudgetCommandHandler` — paired with the query/command they handle.
- **Repositories**: `IBudgetRequestRepository` (abstraction in Application), `InMemoryBudgetRequestRepository` / `OracleBudgetRequestRepository` (impl in Infrastructure).

### 9.2 MediatR usage

Every Controller action that touches data dispatches through `IMediator`. The pattern in `BudgetController` is the reference:

```csharp
public async Task<IActionResult> Index(CancellationToken ct)
{
    var vm = await _mediator.Send(new GetBudgetIndexQuery(), ct);
    return View(vm);
}
```

Do not add business logic in controllers. Controllers map HTTP → query/command, return view/JSON, and handle nothing else.

### 9.3 Oracle access

Follow `ConsolBauReportRepository` exactly:

- Resolve connection string from `IConfiguration["ConnectionStrings:Oracle"]`.
- Open `OracleConnection`, create `OracleCommand`, set `CommandType = StoredProcedure`.
- Use `OracleParameter` with explicit `OracleDbType`. **Always use bind variables — never string-concat into SQL.**
- For RefCursor output, set `OracleDbType.RefCursor` and `Direction = ParameterDirection.Output`.
- Wrap in `using` for `Connection`, `Command`, and `Reader`.
- Map results to domain types in the repository, not in the handler.
- Pass `CancellationToken` through to `ExecuteReaderAsync`.

### 9.4 C# type mapping for Oracle (this database)

| Oracle Type | C# Type |
|---|---|
| `VARCHAR2(n)`, `CHAR(n)` | `string` |
| `NUMBER` (unbounded) | `decimal` for amounts; `long` for ID columns |
| `NUMBER(1,0)` | `bool` (when used as flag) |
| `NUMBER(p,0)` p ≤ 9 | `int` |
| `NUMBER(p,0)` p = 10 to 18 | `long` |
| `NUMBER(p,s)` s > 0 | `decimal` |
| `DATE` | `DateTime` |

**Always use `long` for `FILE_ID` everywhere** — schema is inconsistent (`NUMBER` vs `NUMBER(10,0)`), `long` is safe across all tables.

**Always handle nulls** — most fact-table columns are nullable in this schema:
```csharp
reader.IsDBNull(i) ? (string?)null : reader.GetString(i)
```

### 9.5 Async

All I/O methods are `async Task<T>` and accept a `CancellationToken`. No `.Result`, no `.Wait()`, no `async void` (except event handlers).

### 9.6 Logging

Use injected `ILogger<T>`. Log levels:

- `Trace`/`Debug` — verbose, dev-only.
- `Information` — request boundaries, job start/finish.
- `Warning` — recoverable problems, fallback paths.
- `Error` — exceptions, failed operations. Always pass the exception as the first arg: `_logger.LogError(ex, "Failed to ...")`.
- `Critical` — only for unrecoverable system state.

Never `Console.WriteLine`. Never `DBMS_OUTPUT` style (the legacy PKG uses it; the C# rewrite does not).

### 9.7 Razor / Views

- Use `@model TypeName` at the top — strongly typed views only.
- No business logic in `.cshtml`. Format-only logic (`ToString("N2")`, conditional CSS classes) is fine.
- Tag helpers preferred over HTML helpers.
- Reuse `_Layout.cshtml` and the `Navbar` / `Sidebar` view components — do not introduce a competing layout.
- Backup files (`_Layout_bk.cshtml`, `Default_bk.cshtml`) exist in the repo. Do not edit, copy, or reference them. If they're in your way, ask before deleting.

---

## 10. Authentication & Authorization

- **Scheme:** Windows / Negotiate (Kerberos with NTLM fallback). Configured globally with an `AuthorizeFilter`.
- **Anonymous endpoints:** `/health`, `/routes`, `/adp` only.
- **Identity:** `ClaimsPrincipal.Identity.Name` returns `DOMAIN\user` or `user@domain`. Use `ICurrentUserService` to get a typed `TIPUser` instead of parsing the principal directly.
- **Position-based authorization:** AD `extensionAttribute5` maps to one of `Admin / User / Technical / Underwrite / Pos / Acc / Claim / IT / MKT / NoPermit`. Authorization policies should consume this, not raw AD groups.
- **Do not add JWT, Bearer, ASP.NET Identity, or a local user store.** All authentication is AD.

---

## 11. Workflow with Codex

### 11.1 Before any change

1. Read this file fully.
2. Read `docs/SCHEMA_REFERENCE.md` if the task touches data.
3. Identify which module you're working in (Budget upload / Budget approval / Report / Permission / Settings).
4. Check Section 7 to know whether the module is mocked or wired to Oracle.
5. Check Section 6 to see if a stored procedure already exists for the read path.
6. Check Section 4 — if your change implies schema work, **stop and ask the user** instead of writing the code.

### 11.2 When implementing a new feature

1. Domain types first (in `Budget.Tips.Domain`) — no dependencies, just shape the data.
2. Application abstractions (interfaces, queries, commands, view models).
3. Application handlers (no Oracle code here — call repositories through abstractions).
4. Infrastructure repository implementation.
5. Presentation: controller action → view → DI registration in `WebServiceRegistration.cs` (Presentation) or `ServiceCollectionExtensions.cs` (Infrastructure).
6. Wire AutoMapper profile if ViewModel ↔ Domain mapping is needed.

### 11.3 When asked to fix a bug

1. Reproduce by reading the failing path top-to-bottom.
2. Confirm the bug is real before changing code (don't assume — verify with a unit test or by reading the data flow).
3. Fix at the lowest layer where the root cause lives. Don't patch a symptom in the controller if the bug is in the repository.
4. Note the fix in the PR description, including which layer was touched.

### 11.4 What needs explicit user approval before doing

- Adding a NuGet package.
- Renaming or moving a public type.
- Changing the architecture (new project, new layer).
- Touching anything in Section 8 (known issues).
- Anything that implies schema work (see Section 4).
- Deleting files, even if they appear unused.

### 11.5 What you can do without asking

- Adding a new controller action that follows existing patterns.
- Adding a query/command/handler trio for a new use case.
- Adding a repository method that calls an existing stored procedure.
- Adding a unit test.
- Refactoring within a single file for clarity (without changing public surface).

### 11.6 Communication style

- **Be direct.** Don't pad responses with apologies or filler.
- **Cite the source of truth.** When referring to schema, cite `SCHEMA_REFERENCE.md`. When referring to legacy logic, cite the procedure name from Section 6.
- **Surface uncertainty.** If a request implies schema work or contradicts the rules above, say so before writing any code.

---

## 12. Out of Scope

Codex does **not** handle:

- Database schema design, migrations, seed data, DDL of any kind.
- DBA tasks: indexes, partitioning, statistics, NLS settings, trigger source.
- The legacy PKG source itself — the user is responsible for whether procedures get modified or replaced on the Oracle side. Codex only consumes them.
- Infrastructure: IIS configuration, deployment scripts, Docker, network — unless explicitly requested.
- Production secret management, key rotation.

If a task requires any of the above, surface it and let the user handle that part.

---

## 13. Glossary

| Term            | Meaning |
| --------------- | ------- |
| **BAU**         | Business As Usual — non-project recurring budget (vs. project budget) |
| **STG**         | Staging table — `BUDGET_SMARTREP_STG`, holds raw upload before mapping |
| **TYPE_CODE**   | Discriminator on STG / FILE_INFO: KEY, ACCOUNT, BUDGET, ACTUAL, ADJUST, FORECAST, MAPPING |
| **FORECAST_TYPE** | 0 = base year, 1..3 = Y+1..Y+3 |
| **CURRENT_FLAG** | 0 = archived, 1 = active |
| **MIS_REP_ALS_CODE** | Analysis code on the account master, used as a grouping dimension in expense reports |
| **RefCursor**   | Oracle cursor returned as an `OUT` parameter — the standard read pattern in this codebase |
| **TIP**         | Internal employee identity model (`TIPUser`, `TIPModel`) — wraps AD lookup |
| **PKG**         | Oracle PL/SQL package. The three legacy ones: `PKG_BUDGET_SMARTREP_MANAGE`, `_EXPORT`, `_PERMISSION` |

---

**End of AGENTS.md.** Update this file when architecture, conventions, or module status changes. Update `docs/SCHEMA_REFERENCE.md` when DDL changes (the user is responsible for keeping it in sync with the database).