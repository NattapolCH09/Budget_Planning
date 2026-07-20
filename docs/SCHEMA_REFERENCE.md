# Database Schema Reference — BUDGET_SMARTREP

> **For Claude Code:** This file is the source of truth for what columns exist in the Oracle database. Read this whenever you need to map between C# code and the schema. Do **not** assume columns from PKG file content alone — the schema is what's deployed.
>
> **Database:** Oracle 11g
> **Schema verified:** 2026-05-08
> **Views verified:** 2026-05-15 (all 14 views documented)
> **Total tables:** 32

---

## Table Inventory

| # | Table | Rows | Has PK | Purpose |
|---|---|---:|:---:|---|
| 1 | `BUDGET_DEPARTMENT_MAPPING` | 0 | ❌ | Mapping old→new department code by year |
| 2 | `BUDGET_DEPARTMENT_MAPPING_TMP` | 0 | ❌ | Staging for dept mapping upload |
| 3 | `BUDGET_SMARTREP_ACCOUNT` | 109 | ✅ | Master — chart of account |
| 4 | `BUDGET_SMARTREP_ACCOUNT_LOG` | 6 | ❌ | Audit log (trigger-managed) |
| 5 | `BUDGET_SMARTREP_ACCOUNT_TMP` | 0 | ❌ | Staging for account upload |
| 6 | `BUDGET_SMARTREP_ACTUALDETAIL` | 2,382 | ✅ | Fact — actual amounts |
| 7 | `BUDGET_SMARTREP_ADJUSTDETAIL` | 74 | ❌ | Fact — adjustment amounts |
| 8 | `BUDGET_SMARTREP_ASSETDETAIL` | 0 | ❌ | Fact — asset forecast |
| 9 | `BUDGET_SMARTREP_ASSET_TMP` | 0 | ❌ | Staging for asset upload |
| 10 | `BUDGET_SMARTREP_BUDGETDETAIL` | 159,578 | ❌ | Fact — budget amounts |
| 11 | `BUDGET_SMARTREP_CONTRACTDETAIL` | 119,040 | ❌ | Fact — contract forecast |
| 12 | `BUDGET_SMARTREP_CONTRACT_TMP` | 1,920 | ❌ | Staging for contract upload |
| 13 | `BUDGET_SMARTREP_DEPARTMENT` | 73 | ✅ | Master — department |
| 14 | `BUDGET_SMARTREP_DEPARTMENT_LOG` | 1 | ❌ | Audit log (trigger-managed) |
| 15 | `BUDGET_SMARTREP_DEPT_MAP` | 68 | ❌ | Master — dept mapping group header |
| 16 | `BUDGET_SMARTREP_DEPT_MAP_DTL` | 102 | ❌ | Master — dept mapping group detail (effective-dated) |
| 17 | `BUDGET_SMARTREP_EXPORT_LOG` | 0 | ❌ | Log — export audit |
| 18 | `BUDGET_SMARTREP_FILE_INFO` | 10 | ❌ | Header — current uploaded files |
| 19 | `BUDGET_SMARTREP_FILE_INFO_LOG` | 5 | ❌ | Log — archived file headers |
| 20 | `BUDGET_SMARTREP_FORECASTDETAIL` | 392,400 | ❌ | Fact — forecast (largest table) |
| 21 | `BUDGET_SMARTREP_FORECAST_TMP` | 5,232 | ❌ | Staging for forecast upload |
| 22 | `BUDGET_SMARTREP_PRODEPT_TMP` | 0 | ❌ | Staging for project+dept key upload |
| 23 | `BUDGET_SMARTREP_PROJECT` | 387 | ✅ | Master — project |
| 24 | `BUDGET_SMARTREP_PROJECT_LOG` | 0 | ❌ | Audit log (trigger-managed) |
| 25 | `BUDGET_SMARTREP_ROLEDEPT` | 267 | ✅ | Master — user↔dept role mapping |
| 26 | `BUDGET_SMARTREP_ROLEDEPT_LOG` | 159 | ❌ | Audit log (trigger-managed) |
| 27 | `BUDGET_SMARTREP_ROLEDEPT_TMP` | 0 | ❌ | Staging for role-dept upload |
| 28 | `BUDGET_SMARTREP_STG` | 164,433 | ❌ | Staging — raw upload (multi-type) |
| 29 | `BUDGET_SMARTREP_USER` | 51 | ❌ | Master — system user |
| 30 | `BUDGET_SMARTREP_USER_LOG` | 37 | ❌ | Audit log (trigger-managed) |
| 31 | `BUDGET_SMARTREP_USER_TMP` | 0 | ❌ | Staging for user upload |
| 32 | `BUDGET_SMARTREP_VALIDATE` | 0 | ❌ | Staging — validation workspace |

**Important findings:**

- **No foreign keys exist anywhere.** All relationships are enforced by application logic only.
- **No check constraints exist.** Domain values like `CURRENT_FLAG ∈ {0,1}`, `FORECAST_TYPE ∈ {0,1,2,3}`, `TYPE_CODE ∈ {KEY,ACCOUNT,BUDGET,ACTUAL,ADJUST,FORECAST,MAPPING}` are not enforced at the DB level. C# code must validate these.
- **Only 5 tables have a primary key.** The rest rely on application logic to maintain uniqueness.
- **All `*_LOG` tables are trigger-managed.** Never insert into them from C#.

---

## Views

These are Oracle views layered on top of the base tables. **14 views total.**

> **Rule:** Use the MAP_ID-based views (`VW_BUDGET_SR_*`) for all new web app code.
> The `VW_BUDGET_SMARTREP_*` views expose raw `DEPARTMENT_CODE` (no MAP_ID) and are
> consumed by legacy reporting procedures only.
> **Never use `_BK` views in C# code** — they are backup snapshots of old view definitions
> left for rollback reference only.

### View Usage Guide (Quick Reference)

| Scenario | View to use |
|---|---|
| Department dropdown (new web app) | `VW_BUDGET_SR_DEPARTMENT_LIST` |
| DEPT_CODE → MAP_ID resolution | `VW_BUDGET_SR_MAPPING` + add date filter |
| MAP_ID → DEPT_CODE for a given year | `VW_BUDGET_SR_DEP_CUR` |
| Project cascade dropdown | `VW_BUDGET_SR_PROJECT_BY_YEAR` |
| All projects (no year filter) | `VW_BUDGET_SR_PROJECT_LIST` |
| Budget + Actual + Adjust by MAP_ID | `VW_BUDGET_SR_ACC` |
| How far does loaded data extend? | `VW_BUDGET_SR_MAX_PERIOD_MONTH` |
| Legacy report procedures (read-only) | `VW_BUDGET_SMARTREP_BUDGET/ACTUAL/ADJUST` |
| Anything with `_BK` suffix | ❌ Never |

---

### `VW_BUDGET_SR_DEPARTMENT_LIST` — Active Department Dropdown

**Use for:** the department dropdown in the new web app (`/Budget/Create`, search filters, etc.).

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `MAP_ID` | NUMBER | N | Stable department identity. Primary value to use in C# DTOs. |
| 2 | `DEPARTMENT_NAME` | VARCHAR2(200) | N | = `BUDGET_SMARTREP_DEPT_MAP.MAP_NAME` (canonical, current). |
| 3 | `IS_ACTIVE` | NUMBER(1,0) | N | 1 = active. View already filters to active only, so always 1. |
| 4 | `CURRENT_DEPT_CODES` | VARCHAR2(4000) | Y | Comma-separated list of all DEPT_CODEs currently associated with this MAP_ID. Split on `,` in C#. |
| 5 | `DEPT_CODE_COUNT` | NUMBER | Y | Count of current dept codes for this MAP_ID. |

**Returns:** ~68 rows (one per active MAP_ID).
**Source:** `BUDGET_SMARTREP_DEPT_MAP` LEFT JOIN `BUDGET_SMARTREP_DEPT_MAP_DTL`
filtered by `CURRENT_FLAG = 1` AND `SYSDATE BETWEEN EFFECTIVE_START_DATE AND EFFECTIVE_END_DATE`.

**Business model:** See `CLAUDE.md` Section 5.1. `MAP_ID` is the stable identity; one MAP_ID can map to many DEPT_CODEs (history of rename/reorg). Never expose `DEPT_CODE` as the primary key in new endpoints.

---

### `VW_BUDGET_SR_MAPPING` — DEPT_CODE ↔ MAP_ID Resolution

**Use for:** resolving a raw `DEPARTMENT_CODE` (from a fact table row) to its `MAP_ID`.
Prefer `VW_BUDGET_SR_DEPARTMENT_LIST` for dropdowns, or `BUDGET_SMARTREP_DEPT_MAP_DTL` for
explicit lookups. Querying this view directly is rarely needed in new C# code.

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `MAP_ID` | NUMBER | N | |
| 2 | `MAP_NAME` | VARCHAR2(200) | N | Canonical department name |
| 3 | `DEPT_CODE` | VARCHAR2(50) | N | Raw department code (matches fact table DEPARTMENT_CODE) |
| 4 | `CURRENT_FLAG` | NUMBER(1,0) | N | 1 = currently active mapping |
| 5 | `EFFECTIVE_START_DATE` | DATE | N | |
| 6 | `EFFECTIVE_END_DATE` | DATE | N | |

⚠️ **Filter inconsistency:** This view filters only on `CURRENT_FLAG = 1`. It does **not**
filter `SYSDATE BETWEEN EFFECTIVE_START_DATE AND EFFECTIVE_END_DATE` — unlike
`VW_BUDGET_SR_DEPARTMENT_LIST` and `VW_BUDGET_SR_PROJECT_BY_YEAR` which do apply the date
filter. Rows with future-dated mappings (START_DATE > SYSDATE) will appear here. Add the
date filter explicitly in any C# query that needs current-state only.

---

### `VW_BUDGET_SR_DEP_CUR` — Department + Current Code Per Year

**Use for:** resolving MAP_ID → DEPT_CODE at a specific PERIOD_YEAR. Useful when writing
fact data and needing to know which DEPT_CODE was active for a given MAP_ID in a given year.

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `MAP_ID` | NUMBER | N | Stable department identity |
| 2 | `DEPARTMENT_CODE` | VARCHAR2(50) | Y | The raw DEPT_CODE active for this year |
| 3 | `DEPARTMENT_NAME` | VARCHAR2(200) | N | Canonical name from DEPT_MAP |
| 4 | `PERIOD_YEAR` | NUMBER | Y | The year this code was/is active |

⚠️ When multiple DEPT_CODEs are active for the same MAP_ID in the same year, this view
may return multiple rows per MAP_ID + PERIOD_YEAR. C# must handle or deduplicate.

---

### `VW_BUDGET_SR_ACC` — Budget + Actual + Adjust Amounts (MAP_ID-based)

**Use for:** cross-type aggregation in the new web app — querying Budget, Adjust, and Actual
amounts together for a department identified by MAP_ID. **Not for dropdowns or master reads** —
aggregates across three fact tables and is expensive. Always filter by PERIOD_YEAR and MAP_ID.

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `MAP_ID` | NUMBER | N | Stable department identity (not DEPARTMENT_CODE) |
| 2 | `DEPARTMENT_NAME` | VARCHAR2(200) | N | Canonical name from DEPT_MAP (current, not historical) |
| 3 | `BUDGET_TYPE` | VARCHAR2(50) | Y | BAU or project type |
| 4 | `GROUP_TYPE` | VARCHAR2(50) | Y | Account group |
| 5 | `PROJECT_CODE` | VARCHAR2(50) | Y | |
| 6 | `PROJECT_NAME` | VARCHAR2(1000) | Y | |
| 7 | `ACCOUNT_CODE` | VARCHAR2(50) | Y | |
| 8 | `ACCOUNT_NAME` | VARCHAR2(500) | Y | |
| 9 | `MIS_REP_ALS_CODE` | VARCHAR2(50) | Y | Analysis grouping code |
| 10 | `PERIOD_YEAR` | NUMBER(10,0) | Y | |
| 11 | `PERIOD_MONTH` | NUMBER(10,0) | Y | |
| 12 | `BUDGET_AMOUNT` | NUMBER | Y | From BUDGETDETAIL |
| 13 | `ADJUST_AMOUNT` | NUMBER | Y | From ADJUSTDETAIL |
| 14 | `ACTUAL_AMOUNT` | NUMBER | Y | From ACTUALDETAIL |

**Source:** UNION of `VW_BUDGET_SMARTREP_BUDGET`, `VW_BUDGET_SMARTREP_ADJUST`,
`VW_BUDGET_SMARTREP_ACTUAL` joined to `VW_BUDGET_SR_MAPPING` to resolve MAP_ID.

---

### `VW_BUDGET_SR_PROJECT_BY_YEAR` — Projects Available by Year (Cascade Dropdown)

**Use for:** the cascading project dropdown in the Create wizard
(`/Budget/Create` Step 1: Dept → FY → BudgetType → Project).

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `MAP_ID` | NUMBER | Y | Department identity |
| 2 | `SOURCE_TYPE` | VARCHAR2(8) | Y | `'FORECAST'` or `'BUDGET'` — which fact table the project was found in |
| 3 | `PERIOD_YEAR` | NUMBER | Y | The fiscal year |
| 4 | `BUDGET_TYPE` | VARCHAR2(7) | Y | `'BAU'` or `'Project'` — derived from PROJECT_CODE, not from a join |
| 5 | `PROJECT_CODE` | VARCHAR2(50) | Y | |
| 6 | `PROJECT_NAME` | VARCHAR2(1000) | Y | |

**Returns:** distinct projects that have data in FORECASTDETAIL or BUDGETDETAIL for a
given MAP_ID and year, filtered by date-effective dept mapping.

⚠️ **BUDGET_TYPE derivation rule** (CLAUDE.md §7 Lesson L5): `PROJECT_CODE = 'BAU'` → `'BAU'`;
anything else → `'Project'`. FORECASTDETAIL has ~98% orphan rows with no project master match,
so BUDGET_TYPE is derived directly from PROJECT_CODE — not from a JOIN.

---

### `VW_BUDGET_SR_PROJECT_LIST` — All Projects (No Year Filter)

**Use for:** master project lookup, bulk validation, or admin views. Does not filter by year
or date range. Use `VW_BUDGET_SR_PROJECT_BY_YEAR` when the wizard requires year-scoped data.

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `MAP_ID` | NUMBER | N | Department identity |
| 2 | `BUDGET_TYPE` | VARCHAR2(50) | N | BAU or project type |
| 3 | `PROJECT_CODE` | VARCHAR2(50) | N | |
| 4 | `PROJECT_NAME` | VARCHAR2(1000) | Y | |

---

### `VW_BUDGET_SR_MAX_PERIOD_MONTH` — Latest Loaded Data Period

**Use for:** determining how far the actual/budget data currently extends (e.g. UI labels
like "data available through May 2568").

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `PERIOD_YEAR` | NUMBER(10,0) | Y | CE year |
| 2 | `PERIOD_MONTH` | NUMBER | Y | Max month loaded for this year (1–12) |

Returns one row per year that has any loaded data.

---

### `VW_BUDGET_SMARTREP_BUDGET` — Budget Amounts (Legacy, DEPT_CODE-based)

**Use for:** legacy reporting procedures only. **Do not use in new C# code** — use
`VW_BUDGET_SR_ACC` (MAP_ID-based) instead.

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `DEPARTMENT_CODE` | VARCHAR2(50) | N | Raw dept code — not MAP_ID |
| 2 | `DEPARTMENT_NAME` | VARCHAR2(1000) | Y | From BUDGET_SMARTREP_DEPARTMENT (per-code legacy name) |
| 3 | `BUDGET_TYPE` | VARCHAR2(50) | Y | |
| 4 | `GROUP_TYPE` | VARCHAR2(50) | Y | |
| 5 | `PROJECT_CODE` | VARCHAR2(50) | N | |
| 6 | `PROJECT_NAME` | VARCHAR2(1000) | Y | |
| 7 | `ACCOUNT_CODE` | VARCHAR2(50) | Y | |
| 8 | `ACCOUNT_NAME` | VARCHAR2(500) | Y | |
| 9 | `MIS_REP_ALS_CODE` | VARCHAR2(50) | Y | |
| 10 | `PERIOD_YEAR` | NUMBER(10,0) | N | |
| 11 | `PERIOD_MONTH` | NUMBER(10,0) | N | |
| 12 | `BASE_AMOUNT` | NUMBER | Y | = BUDGET_AMOUNT |
| 13 | `TYPE_CODE` | CHAR(6) | Y | Always `'BUDGET'` (padded to 6 chars) |

⚠️ `TYPE_CODE` is `CHAR(6)`, not `VARCHAR2` — pad-aware comparison needed if filtering.

### `VW_BUDGET_SMARTREP_ACTUAL` — Actual Amounts (Legacy, DEPT_CODE-based)

Same 13-column schema as `VW_BUDGET_SMARTREP_BUDGET`. `BASE_AMOUNT` = ACTUAL_AMOUNT.
`TYPE_CODE` = `'ACTUAL'` (padded to 6 chars). **Do not use in new C# code.**

### `VW_BUDGET_SMARTREP_ADJUST` — Adjustment Amounts (Legacy, DEPT_CODE-based)

Same 13-column schema as `VW_BUDGET_SMARTREP_BUDGET`. `BASE_AMOUNT` = ADJUST_AMOUNT.
`TYPE_CODE` = `'ADJUST'` (padded to 6 chars). **Do not use in new C# code.**

---

### Backup Views (`_BK` suffix) — Do Not Use

Backup snapshots of old view DDL left for DBA rollback reference. **Never reference in C# code.**

| View | Mirrors | Key difference |
|---|---|---|
| `VW_BUDGET_SMARTREP_BUDGET_BK` | `VW_BUDGET_SMARTREP_BUDGET` | Identical schema — old DDL snapshot |
| `VW_BUDGET_SMARTREP_ACTUAL_BK` | `VW_BUDGET_SMARTREP_ACTUAL` | Identical schema — old DDL snapshot |
| `VW_BUDGET_SMARTREP_ADJUST_BK` | `VW_BUDGET_SMARTREP_ADJUST` | Identical schema — old DDL snapshot |
| `VW_BUDGET_SR_ACC_BK` | `VW_BUDGET_SR_ACC` | Col 1 = `DEPARTMENT_CODE VARCHAR2(50)` **nullable** instead of `MAP_ID NOT NULL` — pre-MAP_ID version |

---

## Master Tables

### `BUDGET_SMARTREP_ACCOUNT` — Chart of Account

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `GROUP_TYPE` | VARCHAR2(50) | N | **PK** part 1 — Thai text e.g. "ทรัพย์สินที่ไป", "ค่าใช้จ่าย" |
| 2 | `ACCOUNT_CODE` | VARCHAR2(50) | N | **PK** part 2 |
| 3 | `ACCOUNT_NAME` | VARCHAR2(500) | Y | Thai name |
| 4 | `MIS_REP_ALS_CODE` | VARCHAR2(50) | Y | Analysis grouping code |
| 5 | `ACCOUNT_INDEX` | NUMBER(10,0) | Y | Display sort order |
| 6 | `FILE_ID` | NUMBER | N | Source file traceability |

**PK:** `(GROUP_TYPE, ACCOUNT_CODE)` — composite

### `BUDGET_SMARTREP_DEPARTMENT` — Department

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `DEPARTMENT_CODE` | VARCHAR2(50) | N | **PK** |
| 2 | `DEPARTMENT_NAME` | VARCHAR2(1000) | N | |
| 3 | `FILE_ID` | NUMBER | N | |

### `BUDGET_SMARTREP_PROJECT` — Project

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `DEPARTMENT_CODE` | VARCHAR2(50) | N | **PK** part 1 |
| 2 | `BUDGET_TYPE` | VARCHAR2(50) | N | **PK** part 2 — `BAU` or project type |
| 3 | `PROJECT_CODE` | VARCHAR2(50) | N | **PK** part 3 |
| 4 | `PROJECT_NAME` | VARCHAR2(1000) | Y | |
| 5 | `FILE_ID` | NUMBER | N | |

**PK:** `(DEPARTMENT_CODE, BUDGET_TYPE, PROJECT_CODE)` — composite. Same project code can repeat across departments.

### `BUDGET_SMARTREP_USER` — System User

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `USER_SEQ` | NUMBER(10,0) | N | Surrogate id |
| 2 | `USER_ID` | VARCHAR2(50) | N | Login id (AD username) |
| 3 | `USER_NAME` | VARCHAR2(50) | Y | Display name |
| 4 | `EMAIL` | VARCHAR2(50) | Y | ⚠ Length 50 — short for some emails |
| 5 | `EFFECTIVE_DATE` | DATE | Y | |
| 6 | `CURRENT_FLAG` | NUMBER(1,0) | Y | 0 = inactive, 1 = active |

No PK declared, but `USER_SEQ` and `USER_ID` are NOT NULL — implicit unique.

### `BUDGET_SMARTREP_ROLEDEPT` — User ↔ Department Role

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `DEPARTMENT_CODE` | VARCHAR2(50) | N | **PK** part 1 |
| 2 | `USER_NAME` | VARCHAR2(50) | N | **PK** part 2 — matches `USER.USER_ID` |
| 3 | `EFFECTIVE_DATE` | DATE | Y | |
| 4 | `CURRENT_FLAG` | NUMBER(1,0) | Y | |

**PK:** `(DEPARTMENT_CODE, USER_NAME)`

### `BUDGET_DEPARTMENT_MAPPING` — Old↔New Department Mapping

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `FILE_ID` | NUMBER | Y | |
| 2 | `OLD_DEPARTMENT_CODE` | VARCHAR2(50) | N | |
| 3 | `OLD_DEPARTMENT_NAME` | VARCHAR2(255) | N | |
| 4 | `NEW_DEPARTMENT_CODE` | VARCHAR2(50) | N | |
| 5 | `NEW_DEPARTMENT_NAME` | VARCHAR2(255) | N | |
| 6 | `YEAR` | NUMBER(4,0) | N | Effective year |
| 7 | `CREATED_AT` | DATE | Y | |
| 8 | `UPDATED_AT` | DATE | Y | |

PKG MERGE key: `(OLD_DEPARTMENT_CODE, NEW_DEPARTMENT_CODE, YEAR)` — implicit PK.

### `BUDGET_SMARTREP_DEPT_MAP` + `_DTL` — Department Mapping Groups

Header (`BUDGET_SMARTREP_DEPT_MAP`):

| Col | Name | Type | Null |
|---|---|---|:---:|
| 1 | `MAP_ID` | NUMBER | N |
| 2 | `MAP_NAME` | VARCHAR2(200) | N |
| 3 | `IS_ACTIVE` | NUMBER(1,0) | N |
| 4 | `CREATED_DATE` | DATE | N |
| 5 | `CREATED_BY` | VARCHAR2(50) | Y |
| 6 | `UPDATED_DATE` | DATE | Y |
| 7 | `UPDATED_BY` | VARCHAR2(50) | Y |

Detail (`BUDGET_SMARTREP_DEPT_MAP_DTL`):

| Col | Name | Type | Null |
|---|---|---|:---:|
| 1 | `MAP_DTL_ID` | NUMBER | N |
| 2 | `MAP_ID` | NUMBER | N |
| 3 | `MAP_DEPT_ID` | VARCHAR2(50) | N |
| 4 | `DEPT_CODE` | VARCHAR2(50) | N |
| 5 | `EFFECTIVE_START_DATE` | DATE | N |
| 6 | `EFFECTIVE_END_DATE` | DATE | N |
| 7 | `CURRENT_FLAG` | NUMBER(1,0) | N |
| 8 | `CREATED_DATE` | DATE | N |
| 9 | `CREATED_BY` | VARCHAR2(50) | Y |
| 10 | `UPDATED_DATE` | DATE | Y |
| 11 | `UPDATED_BY` | VARCHAR2(50) | Y |

⚠ **Only tables with full audit columns** (`CREATED_BY`, `UPDATED_BY`, etc.). C# must populate these on every write.

---

## New Workflow Tables

### `BUDGET_SMARTREP_BUDGET_REQUEST` — Budget Request Header

| Col | Name | Type | Null | Notes |
|---|---|---|:---:|---|
| 1  | `REQUEST_ID`        | NUMBER          | N | PK; from sequence `SEQ_BT_REQUEST` |
| 2  | `MAP_ID`            | NUMBER          | N | Dept identity (BUDGET_SMARTREP_DEPT_MAP.MAP_ID) |
| 3  | `FISCAL_YEAR`       | NUMBER(4,0)     | N | Christian Era (ค.ศ.) |
| 4  | `BUDGET_TYPE`       | VARCHAR2(20)    | N | 'BAU' or project code |
| 5  | `PROJECT_CODE`      | VARCHAR2(50)    | Y | NULL when BUDGET_TYPE='BAU' |
| 6  | `STATUS`            | VARCHAR2(20)    | N | Draft / Pending / WaitApprove / Approved / Confirmed / Rejected / Revise / Cancelled |
| 7  | `NOTES`             | VARCHAR2(2000)  | Y | |
| 8  | `TOTAL_BUDGET`      | NUMBER          | Y | Approved budget (≈ BUDGETDETAIL sum) |
| 9  | `TOTAL_FORECAST`    | NUMBER          | Y | Sum of all forecast lines |
| 10 | `CREATED_BY`        | VARCHAR2(100)   | N | DOMAIN\user from Windows auth |
| 11 | `CREATED_AT`        | DATE            | N | |
| 12 | `REVISION_COUNT`    | NUMBER(10,0)    | N | Incremented on each UPDATE; starts at 0 |
| 13 | `SUBMITTED_BY`      | VARCHAR2(100)   | Y | Set when STATUS → Pending |
| 14 | `SUBMITTED_AT`      | DATE            | Y | |
| 15 | `LAST_MODIFIED_BY`  | VARCHAR2(100)   | Y | |
| 16 | `LAST_MODIFIED_AT`  | DATE            | Y | |

Sequence: `SEQ_BT_REQUEST`

---

### `BUDGET_SMARTREP_REQUEST_DETAIL` — Budget Request Line Items

One row per (request × account × month × forecast type × item name).

| Col | Name | Type | Null | Notes |
|---|---|---|:---:|---|
| 1 | `REQUEST_ID`       | NUMBER          | N | FK → BUDGET_SMARTREP_BUDGET_REQUEST.REQUEST_ID |
| 2 | `DEPARTMENT_CODE`  | VARCHAR2(50)    | N | DEPT_CODE at time of save (resolved from MAP_ID) |
| 3 | `PROJECT_CODE`     | VARCHAR2(50)    | N | 'BAU' when not a project request |
| 4 | `ACCOUNT_CODE`     | VARCHAR2(50)    | N | |
| 5 | `PERIOD_YEAR`      | NUMBER(4,0)     | N | Christian Era (ค.ศ.) |
| 6 | `PERIOD_MONTH`     | NUMBER(2,0)     | N | 1–12 |
| 7 | `FORECAST_TYPE`    | NUMBER(1,0)     | N | 0=current year / 1=Y+1 / 2=Y+2 / 3=Y+3 |
| 8 | `FORECAST_AMOUNT`  | NUMBER          | Y | Zero-amount rows are NOT stored |
| 9 | `ITEM_NAME`        | VARCHAR2(500)   | Y | **NULL** = aggregated OPEX row (old data / main grid); **NOT NULL** = per-item row from asset or brain panel |
| 10 | `CONTRACT_TYPE`   | VARCHAR2(255)   | Y | Brain account (`60207001`) lines only — the fixed CT-group name (must match wizard `brainContractTypes`). **NULL** for OPEX/asset and legacy rows. (added 2026-06; widened 60→255 same month — Thai CT-group names are ~184 bytes in UTF-8, exceeded a 60-byte column) |
| 11 | `ITEM_SEQ`        | NUMBER          | Y | Per-item running number within a request (asset/brain). 0 = OPEX. Lets same-named items coexist. Part of the unique index. |
| 12 | `ITEM_QTY`        | NUMBER          | Y | Sub-row quantity for asset/brain (DBA-applied 2026-06-19). NULL on legacy rows → C# `NVL(ITEM_QTY, 1)` reads back as 1. Payload only — not part of the unique key. |
| 13 | `ITEM_DURATION_Y` | NUMBER          | Y | Asset lifespan years (e.g. 5, 10, 20). NULL for brain/OPEX/legacy rows. DBA-applied 2026-06. C# maps NULL to `(int?)null`; stored/read as-is (no NVL default). |

**`ITEM_NAME` semantics (added 2026-05):**
- OPEX accounts (main grid): always NULL — amounts are aggregated per (account × month × forecast type).
- Asset accounts (`10604001`–`10701001`) and Brain account (`60207001`): NOT NULL = one row per named item per month.
- Old data saved before this column existed will have ITEM_NAME = NULL for all rows; the C# display path falls back to the Oracle ASSETDETAIL / brainRows aggregated path in that case.

No declared PK. Unique index `UX_BSREP_REQ_DETAIL` (function-based) enforces uniqueness on
(REQUEST_ID, ACCOUNT_CODE, PERIOD_YEAR, PERIOD_MONTH, FORECAST_TYPE, `NVL(ITEM_NAME,'#OPEX#')`, `NVL(CONTRACT_TYPE,'#NONE#')`).
`CONTRACT_TYPE` was added to the key in 2026-06 so brain lines that share an item name across different
CT groups no longer collide. (`PERIOD_YEAR` is part of the key too — earlier revisions of this note omitted it.)

---

### `BUDGET_SMARTREP_REQ_COMMENT` — Request Comments

| Col | Name | Type | Null |
|---|---|---|:---:|
| 1 | `COMMENT_ID`        | NUMBER          | N |
| 2 | `REQUEST_ID`        | NUMBER          | N |
| 3 | `COMMENT_TEXT`      | VARCHAR2(2000)  | N |
| 4 | `COMMENT_TYPE`      | VARCHAR2(20)    | N | values: 'system' / 'regular' / 'action' |
| 5 | `CREATED_BY`        | VARCHAR2(100)   | N |
| 6 | `CREATED_AT`        | DATE            | N |
| 7 | `PARENT_COMMENT_ID` | NUMBER          | Y |
| 8 | `IS_DELETED`        | NUMBER(1,0)     | N |

Sequence: `SEQ_BT_COMMENT`

### `BUDGET_SMARTREP_REQ_HISTORY` — Request Status Audit Trail

| Col | Name | Type | Null |
|---|---|---|:---:|
| 1 | `HISTORY_ID`   | NUMBER         | N |
| 2 | `REQUEST_ID`   | NUMBER         | N |
| 3 | `FROM_STATUS`  | VARCHAR2(20)   | Y | null = initial create |
| 4 | `TO_STATUS`    | VARCHAR2(20)   | N |
| 5 | `ACTION_BY`    | VARCHAR2(100)  | N |
| 6 | `ACTION_AT`    | DATE           | N |
| 7 | `REMARK`       | VARCHAR2(1000) | Y |

Sequence: `SEQ_BT_HISTORY`

---

## Fact / Detail Tables

### `BUDGET_SMARTREP_BUDGETDETAIL` — Budget

| Col | Name | Type | Null |
|---|---|---|:---:|
| 1 | `FILE_ID` | NUMBER(10,0) | N |
| 2 | `DEPARTMENT_CODE` | VARCHAR2(50) | N |
| 3 | `PROJECT_CODE` | VARCHAR2(50) | N |
| 4 | `ACCOUNT_CODE` | VARCHAR2(50) | N |
| 5 | `PERIOD_YEAR` | NUMBER(10,0) | N |
| 6 | `PERIOD_MONTH` | NUMBER(10,0) | N |
| 7 | `BUDGET_AMOUNT` | NUMBER | Y |

⚠ No PK but PKG treats `(DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE, PERIOD_YEAR, PERIOD_MONTH)` as unique key.

### `BUDGET_SMARTREP_ACTUALDETAIL` — Actual

| Col | Name | Type | Null |
|---|---|---|:---:|
| 1 | `FILE_ID` | NUMBER | N |
| 2 | `DEPARTMENT_CODE` | VARCHAR2(50) | N |
| 3 | `PROJECT_CODE` | VARCHAR2(50) | N |
| 4 | `ACCOUNT_CODE` | VARCHAR2(50) | N |
| 5 | `PERIOD_YEAR` | NUMBER(10,0) | N |
| 6 | `PERIOD_MONTH` | NUMBER(10,0) | N |
| 7 | `ACTUAL_AMOUNT` | NUMBER | Y |

**PK:** `(DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE, PERIOD_YEAR, PERIOD_MONTH)` — only fact table with declared PK.

### `BUDGET_SMARTREP_ADJUSTDETAIL` — Adjustment

Same shape as ACTUALDETAIL but with `ADJUST_AMOUNT` instead of `ACTUAL_AMOUNT`. No PK.

### `BUDGET_SMARTREP_FORECASTDETAIL` — Forecast (largest table)

| Col | Name | Type | Null |
|---|---|---|:---:|
| 1 | `FILE_ID` | NUMBER | Y |
| 2 | `DEPARTMENT_CODE` | VARCHAR2(20) | Y |
| 3 | `PROJECT_CODE` | VARCHAR2(50) | Y |
| 4 | `PROJECT_NAME` | VARCHAR2(500) | Y |
| 5 | `ACCOUNT_CODE` | VARCHAR2(20) | Y |
| 6 | `PERIOD_YEAR` | NUMBER(4,0) | Y |
| 7 | `PERIOD_MONTH` | NUMBER(2,0) | Y |
| 8 | `FORECAST_TYPE` | NUMBER(1,0) | Y |
| 9 | `FORECAST_BUDGET` | NUMBER | Y |
| 10 | `FORECAST_AMOUNT` | NUMBER | Y |

⚠ **All columns nullable.** PKG MERGE key: `(DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE, PERIOD_YEAR, PERIOD_MONTH, FORECAST_TYPE)`.
⚠ **`DEPARTMENT_CODE`/`ACCOUNT_CODE` are VARCHAR2(20)** here — shorter than master tables (50). Always TRIM/UPPER before joining.
⚠ 392,400 rows — paging required for any read.
⚠ **`PERIOD_YEAR` semantics: stored value = target spend year, NOT the budget submission year.**
  - `FORECAST_TYPE=2` rows: `PERIOD_YEAR = submission_year + 2` (money planned for 2 years ahead)
  - `FORECAST_TYPE=3` rows: `PERIOD_YEAR = submission_year + 3` (money planned for 3 years ahead)
  - Verified: submission_year=2025 → FT=2 has MIN/MAX(PERIOD_YEAR)=2027; FT=3 has MIN/MAX=2028
  - **Roll-forward read:** query `(PERIOD_YEAR = fy+1 AND FORECAST_TYPE=2) OR (PERIOD_YEAR = fy+2 AND FORECAST_TYPE=3)` — no loop, no lookback.
  - **Web app promote write:** `SP_CONFIRM_BUDGET_REQUEST` stores `PERIOD_YEAR = REQUEST_DETAIL.PERIOD_YEAR + REQUEST_DETAIL.FORECAST_TYPE` — aligns with this convention.

### `BUDGET_SMARTREP_ASSETDETAIL` — Asset Forecast

| Col | Name | Type | Null |
|---|---|---|:---:|
| 1 | `FILE_ID` | NUMBER | Y |
| 2 | `DEPARTMENT_CODE` | VARCHAR2(20) | Y |
| 3 | `PROJECT_CODE` | VARCHAR2(50) | Y |
| 4 | `ACCOUNT_CODE` | VARCHAR2(20) | Y |
| 5 | `PERIOD_YEAR` | NUMBER(4,0) | Y |
| 6 | `PERIOD_MONTH` | NUMBER(2,0) | Y |
| 7 | `FORECAST_TYPE` | NUMBER(1,0) | Y |
| 8 | `FORECAST_AMOUNT` | NUMBER | Y |
| 9 | `ASSET_SUB_TYPE` | VARCHAR2(100) | Y |
| 10 | `ASSET_LIFESPAN_Y` | NUMBER(4,0) | Y |

PKG MERGE key adds `ASSET_SUB_TYPE` to the standard 6-field key.

### `BUDGET_SMARTREP_CONTRACTDETAIL` — Contract Forecast

| Col | Name | Type | Null |
|---|---|---|:---:|
| 1 | `FILE_ID` | NUMBER | Y |
| 2 | `DEPARTMENT_CODE` | VARCHAR2(20) | Y |
| 3 | `PROJECT_CODE` | VARCHAR2(50) | Y |
| 4 | `ACCOUNT_CODE` | VARCHAR2(20) | Y |
| 5 | `PERIOD_YEAR` | NUMBER(4,0) | Y |
| 6 | `PERIOD_MONTH` | NUMBER(2,0) | Y |
| 7 | `FORECAST_TYPE` | NUMBER(1,0) | Y |
| 8 | `FORECAST_BUDGET` | NUMBER | Y |
| 9 | `FORECAST_AMOUNT` | NUMBER | Y |
| 10 | `CONTRACT_TYPE` | VARCHAR2(255) | Y |
| 11 | `CONTRACT_SUB_TYPE` | VARCHAR2(500) | Y |
| 12 | `CONTRACT_START_DATE` | DATE | Y |
| 13 | `CONTRACT_END_DATE` | DATE | Y |
| 14 | `CONTRACT_DURATION_Y` | NUMBER(3,0) | Y |
| 15 | `CONTRACT_TOTAL_VALUE` | NUMBER(18,2) | Y |

PKG MERGE key: standard 6 + `CONTRACT_TYPE` + `CONTRACT_SUB_TYPE`.
⚠ `CONTRACT_TMP.CONTRACT_SUB_TYPE` is `VARCHAR2(255)` but main is `VARCHAR2(500)` — truncation risk on promote.

---

## File / Log Tables

### `BUDGET_SMARTREP_FILE_INFO` — Active File Headers

| Col | Name | Type | Null |
|---|---|---|:---:|
| 1 | `FILE_SEQ` | NUMBER | N | Surrogate (max+1 by PKG) |
| 2 | `FILE_ID` | NUMBER | N | Per-type running id |
| 3 | `FILE_NAME` | VARCHAR2(100) | N | |
| 4 | `TYPE_CODE` | VARCHAR2(50) | N | KEY/ACCOUNT/BUDGET/ACTUAL/ADJUST/FORECAST/MAPPING |
| 5 | `COUNT_DATA` | NUMBER | Y | Row count from upload |
| 6 | `SUM_AMOUNT` | NUMBER | Y | Sum of amount column |
| 7 | `EFFECTIVE_DATE` | DATE | Y | |
| 8 | `CURRENT_FLAG` | NUMBER(1,0) | Y | |
| 9 | `FILE_CREATE_DATE` | DATE | Y | |
| 10 | `FILE_UPDATE_DATE` | DATE | Y | |

**TYPE_CODE values in use:**

| TYPE_CODE | Source | Written by |
|---|---|---|
| `KEY` | PRODEPT_TMP upload | `UPSERT_MASTER_KEY` PKG proc |
| `ACCOUNT` | ACCOUNT_TMP upload | `UPSERT_MASTER_KEY` PKG proc |
| `BUDGET` | Excel upload | `SP_BUDGET_SMARTREP_MAPPING` PKG proc |
| `ACTUAL` | Excel upload | `SP_BUDGET_SMARTREP_MAPPING` PKG proc |
| `ADJUST` | Excel upload | `SP_BUDGET_SMARTREP_MAPPING` PKG proc |
| `FORECAST` | Excel upload **AND** web app Confirm | `SP_BUDGET_SMARTREP_MAPPING` (Excel) / `SP_CONFIRM_BUDGET_REQUEST` (web app) |
| `MAPPING` | DEPT_MAPPING upload | `SP_BUDGET_SMARTREP_MAPPING` PKG proc |

**Web app Confirm flow (TYPE_CODE = 'FORECAST'):**
When the "confirm" action fires (Pending → Confirmed), `OracleBudgetDetailRepository.PromoteToForecastDetailAsync` performs 4 steps:
1. Call `SELCET_MAX_SEQ('FORECAST', p_id OUT, p_seq OUT)` → new `FILE_ID` (per-FORECAST counter) and `FILE_SEQ` (global).
2. Archive previous: `UPDATE FILE_INFO SET CURRENT_FLAG=0 WHERE FILE_NAME LIKE 'WEBAPP-REQ-{requestId}-%'`.
3. INSERT new `FILE_INFO` row: `FILE_NAME='WEBAPP-REQ-{requestId}-V{fileId}'`, `TYPE_CODE='FORECAST'`, `CURRENT_FLAG=1`.
4. Call `SP_CONFIRM_BUDGET_REQUEST(p_request_id, p_file_id, p_rows_merged OUT)` to MERGE OPEX rows into `FORECASTDETAIL`.

**`SELCET_MAX_SEQ` proc — note: SELCET not SELECT (typo in PKG — preserve exactly):**
`SELCET_MAX_SEQ(p_type_code IN VARCHAR2, p_id OUT NUMBER, p_seq OUT NUMBER)`
- `p_id` = `NVL(MAX(FILE_ID), 0) + 1` WHERE `TYPE_CODE = p_type_code` (per-TYPE_CODE counter)
- `p_seq` = `NVL(MAX(FILE_SEQ), 0) + 1` (global across ALL TYPE_CODEs)

Do NOT use the Oracle sequence `SEQ_STG_SR_EXCEL_FILE_INFO` — the PKG uses MAX+1 internally, not this sequence.

### `BUDGET_SMARTREP_FILE_INFO_LOG` — Archived File Headers

Same columns as `FILE_INFO` plus `USER_ID VARCHAR2(50) NOT NULL` (the user who archived). Populated by `SP_INSERT_FILE_INFO_LOG`.

### `BUDGET_SMARTREP_EXPORT_LOG` — Export Audit

| Col | Name | Type | Null |
|---|---|---|:---:|
| 1 | `EXPORT_ID` | NUMBER | Y |
| 2 | `USER_ID` | VARCHAR2(100) | Y |
| 3 | `DEPARTMENT_CODE` | VARCHAR2(100) | Y |
| 4 | `PERIOD_YEAR_START` | NUMBER | Y |
| 5 | `PERIOD_YEAR_END` | NUMBER | Y |
| 6 | `EXPORT_TYPE` | VARCHAR2(100) | Y |
| 7 | `EFFECTIVE_DATE` | DATE | Y |
| 8 | `CURRENT_FLAG` | NUMBER(1,0) | Y |

⚠ All nullable. C# should populate all fields on insert.

---

## Staging Tables (TMP)

These are **truncated before each upload** by `SP_TRUNCATE_TABLE`. Schema usually mirrors the target table minus FILE_ID constraints.

| Staging | Promotes to | Notes |
|---|---|---|
| `BUDGET_SMARTREP_ACCOUNT_TMP` | `ACCOUNT` | |
| `BUDGET_SMARTREP_PRODEPT_TMP` | `PROJECT` + `DEPARTMENT` | One staging splits into two masters |
| `BUDGET_SMARTREP_USER_TMP` | `USER` | TMP missing `EFFECTIVE_DATE` and `CURRENT_FLAG` — C# must add on promote |
| `BUDGET_SMARTREP_ROLEDEPT_TMP` | `ROLEDEPT` | TMP missing `EFFECTIVE_DATE` and `CURRENT_FLAG` |
| `BUDGET_SMARTREP_FORECAST_TMP` | `FORECASTDETAIL` | |
| `BUDGET_SMARTREP_ASSET_TMP` | `ASSETDETAIL` | |
| `BUDGET_SMARTREP_CONTRACT_TMP` | `CONTRACTDETAIL` | ⚠ `CONTRACT_SUB_TYPE` length differs (255 vs 500) |
| `BUDGET_DEPARTMENT_MAPPING_TMP` | `BUDGET_DEPARTMENT_MAPPING` | |
| `BUDGET_SMARTREP_STG` | `BUDGETDETAIL` / `ACTUALDETAIL` / `ADJUSTDETAIL` | One STG, three targets via `TYPE_CODE` |
| `BUDGET_SMARTREP_VALIDATE` | (validation only — no promote) | Used as workspace by `SP_CHECK_VALIDATE` |

### `BUDGET_SMARTREP_STG` — Multi-purpose staging

| Col | Name | Type | Null |
|---|---|---|:---:|
| 1 | `FILE_ID` | NUMBER | Y |
| 2 | `DEPARTMENT_CODE` | VARCHAR2(50) | Y |
| 3 | `PROJECT_CODE` | VARCHAR2(50) | Y |
| 4 | `ACCOUNT_CODE` | VARCHAR2(50) | Y |
| 5 | `BASE_AMOUNT` | NUMBER | Y |
| 6 | `PERIOD_YEAR` | NUMBER | Y |
| 7 | `PERIOD_MONTH` | NUMBER | Y |
| 8 | `EFFECTIVE_DATE` | DATE | Y |
| 9 | `CURRENT_FLAG` | NUMBER(1,0) | Y |
| 10 | `TYPE_CODE` | VARCHAR2(50) | Y |

⚠ Single table services 3 different fact tables. `TYPE_CODE` discriminates. `BASE_AMOUNT` becomes `BUDGET_AMOUNT`/`ACTUAL_AMOUNT`/`ADJUST_AMOUNT` after promote.
⚠ 164,433 rows — never SELECT * without filter.

---

## Audit / Log Tables (Trigger-Managed)

**Do NOT insert into these from C#.** Triggers populate them automatically when the parent table changes.

| Log Table | Tracks | Pattern |
|---|---|---|
| `BUDGET_SMARTREP_ACCOUNT_LOG` | ACCOUNT changes | `*_NEW`/`*_OLD` columns + `ACTION_TYPE` + `EFFECTIVE_DATE` |
| `BUDGET_SMARTREP_DEPARTMENT_LOG` | DEPARTMENT changes | Same |
| `BUDGET_SMARTREP_PROJECT_LOG` | PROJECT changes | Same |
| `BUDGET_SMARTREP_USER_LOG` | USER changes | + `UPDATE_BY`, `UPDATE_DATE` |
| `BUDGET_SMARTREP_ROLEDEPT_LOG` | ROLEDEPT changes | + `UPDATE_BY`, `UPDATE_DATE` |
| `BUDGET_SMARTREP_FILE_INFO_LOG` | FILE_INFO archive | Populated by `SP_INSERT_FILE_INFO_LOG` (not a trigger — explicit call) |

**For Claude Code:** Read-only access from C# is fine (e.g. for audit history view). Never INSERT/UPDATE/DELETE.

---

## C# Type Mapping Reference

| Oracle Type | C# Type | Reader Method |
|---|---|---|
| `VARCHAR2(n)`, `NVARCHAR2(n)`, `CHAR(n)`, `NCHAR(n)` | `string` | `GetString(i)` |
| `NUMBER` (no precision) | `decimal` (or `long` for ID columns) | `GetDecimal(i)` |
| `NUMBER(1,0)` | `bool` (when 0/1) or `byte` | `GetByte(i)` |
| `NUMBER(p,0)` p ≤ 9 | `int` | `GetInt32(i)` |
| `NUMBER(p,0)` p ≤ 18 | `long` | `GetInt64(i)` |
| `NUMBER(p,s)` s > 0 | `decimal` | `GetDecimal(i)` |
| `DATE` | `DateTime` | `GetDateTime(i)` |
| `TIMESTAMP` | `DateTime` | `GetDateTime(i)` |

**Always handle nulls.** Most fact-table columns are nullable. Use:
```csharp
reader.IsDBNull(i) ? (string?)null : reader.GetString(i)
```

**For `FILE_ID`:** Use `long` (Int64) everywhere — schema is inconsistent (`NUMBER` vs `NUMBER(10,0)`), `long` is safe across all tables.

---

## Common Pitfalls When Mapping to C#

1. **`DEPARTMENT_CODE` length differs by table.** Master = 50, Forecast/Asset/Contract = 20. Use `VARCHAR2(50)` in C# DTOs to be safe; trim before insert into 20-char columns.
2. **`ACCOUNT_CODE` same issue.** Same mitigation.
3. **`PERIOD_YEAR`/`PERIOD_MONTH` width varies.** All fit in `int`, but validate range (year 4-digit, month 1–12).
4. **`FILE_ID` may be `null` in fact tables.** PKG enforces NOT NULL via INSERT logic, but DDL allows null — guard reads.
5. **No FK means orphan rows are possible.** When joining, expect `LEFT JOIN` and handle nulls.
6. **`EMAIL VARCHAR2(50)` is short.** Real corporate emails can exceed 50 chars. Truncate or fail-fast on input.
7. **`DEPT_MAP_DTL.DEPT_CODE` vs other tables' `DEPARTMENT_CODE`** — different column name for the same concept. Don't auto-rename.
8. **Audit columns exist only on `DEPT_MAP` and `DEPT_MAP_DTL`.** Other masters lack `CREATED_BY`/`UPDATED_BY` — track changes via `*_LOG` tables (read-only for C#).

---

## Procedure → Table Cross-Reference

Quick lookup: which tables does each PKG procedure touch?

| Procedure | Reads | Writes |
|---|---|---|
| `SP_BUDGET_SMARTREP_MAPPING` ('BUDGET') | `BUDGET_SMARTREP_STG` | `BUDGET_SMARTREP_BUDGETDETAIL` |
| `SP_BUDGET_SMARTREP_MAPPING` ('ACTUAL') | `BUDGET_SMARTREP_STG` | `BUDGET_SMARTREP_ACTUALDETAIL` (MERGE) |
| `SP_BUDGET_SMARTREP_MAPPING` ('ADJUST') | `BUDGET_SMARTREP_STG` | `BUDGET_SMARTREP_ADJUSTDETAIL` |
| `SP_BUDGET_SMARTREP_MAPPING` ('FORECAST') | `FORECAST_TMP`, `ASSET_TMP`, `CONTRACT_TMP` | `FORECASTDETAIL`, `ASSETDETAIL`, `CONTRACTDETAIL` (MERGE) |
| `SP_BUDGET_SMARTREP_MAPPING` ('MAPPING') | `BUDGET_DEPARTMENT_MAPPING_TMP` | `BUDGET_DEPARTMENT_MAPPING` (MERGE) |
| `UPSERT_MASTER_KEY` ('KEY') | `PRODEPT_TMP` | `PROJECT`, `DEPARTMENT`, `FILE_INFO` (MERGE+DELETE) |
| `UPSERT_MASTER_KEY` ('ACCOUNT') | `ACCOUNT_TMP` | `ACCOUNT`, `FILE_INFO` (MERGE+DELETE) |
| `SP_TRUNCATE_TABLE` | (none) | TRUNCATE on whitelisted TMP tables |
| `SP_CHECK_VALIDATE` | `VALIDATE` + masters | (read-only) |
| `SP_CHECK_MASTERKEY_VALIDATE` | `PRODEPT_TMP`, `ACCOUNT_TMP` | (read-only) |
| `SP_CONFIRM_BUDGET_REQUEST` | `BUDGET_SMARTREP_REQUEST_DETAIL` (ITEM_NAME IS NULL rows only) | `BUDGET_SMARTREP_FORECASTDETAIL` (MERGE); `BUDGET_SMARTREP_FILE_INFO` (INSERT handled by C# before call) |
| `SP_INSERT_FILE_INFO_LOG` | `FILE_INFO` | `FILE_INFO_LOG`, then DELETE from `FILE_INFO` (via `SP_BUDGET_REMOVE_FILE_ID`) |
| `SP_BUDGET_REMOVE_FILE_ID` | `FILE_INFO` | DELETE from detail tables + `FILE_INFO` |
| `INSERT_EXPORT_LOG` | (none) | `EXPORT_LOG` |
| `GET_BUDGET_DATA` / `GET_ACTUAL_DATA` | `FORECASTDETAIL`, `BUDGET_DEPARTMENT_MAPPING`, `ACCOUNT`, `PROJECT` | (read-only) |
| `GET_ASSET_DATA` | `ASSETDETAIL` | (read-only) |
| `GET_CONTRACT_DATA` | `CONTRACTDETAIL` | (read-only) |
| `BAU_ASSET_SUMMARY` / `PROJECT_ASSET_SUMMARY` | `FORECASTDETAIL` | (read-only) |
| `PROJECT_GENARAL_PROPERTY` / `PROJECT_EXPENSES` | `ACCOUNT`, `BUDGETDETAIL`, `ACTUALDETAIL` | (read-only, dynamic SQL) |

### `SP_CONFIRM_BUDGET_REQUEST` — Web App Confirm Promote

**Added by DBA 2026-05 — not in original legacy PKG.**

**Signature:**
```sql
SP_CONFIRM_BUDGET_REQUEST(
    p_request_id  IN  NUMBER,
    p_file_id     IN  NUMBER,
    p_rows_merged OUT NUMBER
)
```

**What it does:** MERGEs OPEX lines from `BUDGET_SMARTREP_REQUEST_DETAIL` into `BUDGET_SMARTREP_FORECASTDETAIL`.

**MERGE key:** `(DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE, PERIOD_YEAR, PERIOD_MONTH, FORECAST_TYPE)` on target.

**PERIOD_YEAR transform (critical):** source stores `PERIOD_YEAR` as the filing year. The MERGE source derives the target PERIOD_YEAR as `REQUEST_DETAIL.PERIOD_YEAR + REQUEST_DETAIL.FORECAST_TYPE`. Example: PERIOD_YEAR=2025, FORECAST_TYPE=2 → FORECASTDETAIL PERIOD_YEAR=2027.

**Source filter:** `WHERE REQUEST_ID = p_request_id AND ITEM_NAME IS NULL AND FORECAST_AMOUNT IS NOT NULL`
- `ITEM_NAME IS NULL` = OPEX rows only. Asset/Brain rows (`ITEM_NAME IS NOT NULL`) excluded — Phase 1.
- Amounts are `SUM(FORECAST_AMOUNT) GROUP BY` key (defensive against duplicates).
- `SUBSTR(DEPARTMENT_CODE, 1, 20)` applied — REQUEST_DETAIL is VARCHAR2(50), FORECASTDETAIL is VARCHAR2(20).

**On MATCHED (update):** overwrites `FILE_ID`, `FORECAST_BUDGET=0`, `FORECAST_AMOUNT`; `PROJECT_NAME` uses `NVL(src, tgt)` — keeps existing name if no project master match (handles BAU rows).
**On NOT MATCHED (insert):** inserts full row.

**Re-confirm safety:** MERGE is idempotent. Re-confirming after a Revise→Confirm cycle overwrites the previous data for the same (dept/project/account/year/month/FT) key.

**`p_rows_merged`:** returns `SQL%ROWCOUNT` — total rows inserted + updated. Log this in C# at Information level. Negative value = error; C# caller throws `InvalidOperationException`.

**C# caller:** `OracleBudgetDetailRepository.PromoteToForecastDetailAsync(long requestId, string confirmedBy, CancellationToken ct)` — ✅ **implemented** and wired in `BudgetReviewActionHandler` for "confirm" action.

---

**End of schema reference.** Update when DDL changes. Source of truth = the database; this file is a snapshot.
