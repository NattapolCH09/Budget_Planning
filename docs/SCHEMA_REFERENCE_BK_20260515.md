# Database Schema Reference — BUDGET_SMARTREP
# BACKUP — original as of 2026-05-15 (before views update)

> **For Claude Code:** This file is the source of truth for what columns exist in the Oracle database. Read this whenever you need to map between C# code and the schema. Do **not** assume columns from PKG file content alone — the schema is what's deployed.
>
> **Database:** Oracle 11g
> **Schema verified:** 2026-05-08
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

These are Oracle views layered on top of the base tables. **Use views, not base tables, for the read scenarios they cover** — the views encode business rules that the base tables alone do not.

### `VW_BUDGET_SR_DEPARTMENT_LIST` — Active Department Dropdown

**Use for:** the department dropdown in the new web app (`/Budget/Create`, search filters, etc.).

| Col | Name | Type | Null | Note |
|---|---|---|:---:|---|
| 1 | `MAP_ID` | NUMBER | N | Stable department identity. Primary value to use in C# DTOs. |
| 2 | `DEPARTMENT_NAME` | VARCHAR2(200) | N | = `BUDGET_SMARTREP_DEPT_MAP.MAP_NAME` (canonical, current). |
| 3 | `IS_ACTIVE` | NUMBER(1,0) | N | 1 = active. View already filters to active only, so always 1. |
| 4 | `CURRENT_DEPT_CODES` | VARCHAR2 (LISTAGG) | Y | Comma-separated list of all DEPT_CODEs currently associated with this MAP_ID. C# must split on `,`. |
| 5 | `DEPT_CODE_COUNT` | NUMBER | N | Count of current dept codes for this MAP_ID. |

**Returns:** ~68 rows (one per active MAP_ID).
**Source:** `BUDGET_SMARTREP_DEPT_MAP` LEFT JOIN `BUDGET_SMARTREP_DEPT_MAP_DTL` filtered by `CURRENT_FLAG = 1` and `SYSDATE BETWEEN EFFECTIVE_START_DATE AND EFFECTIVE_END_DATE`.

**Business model:** See `CLAUDE.md` Section 5.1 — Department Identity Model. The short version: `MAP_ID` is the stable identity; one MAP_ID can map to many DEPT_CODEs (history of rename/reorg). Never expose `DEPT_CODE` as the primary key in new endpoints.

### `VW_BUDGET_SR_ACC` (existing) — Budget + Actual + Adjust amounts joined to mapping

Used by legacy reporting. **Do not use for dropdowns or master-data reads** — it aggregates over fact tables and is expensive. Acceptable for report queries only.

Columns: `MAP_ID, DEPARTMENT_NAME, BUDGET_TYPE, GROUP_TYPE, PROJECT_CODE, PROJECT_NAME, ACCOUNT_CODE, ACCOUNT_NAME, MIS_REP_ALS_CODE, PERIOD_YEAR, PERIOD_MONTH, BUDGET_AMOUNT, ADJUST_AMOUNT, ACTUAL_AMOUNT`.

Note: `DEPARTMENT_NAME` in this view is `MAPP.MAP_NAME` (current canonical name), **not** the historical name at PERIOD_YEAR.

### `VW_BUDGET_SR_MAPPING` (existing, referenced by `VW_BUDGET_SR_ACC`)

Source of the dept_code ↔ map_id resolution. C# code should generally not query this directly — use `VW_BUDGET_SR_DEPARTMENT_LIST` for dropdown, or use `BUDGET_SMARTREP_DEPT_MAP_DTL` for explicit lookups.

### `VW_BUDGET_SMARTREP_BUDGET` / `VW_BUDGET_SMARTREP_ADJUST` / `VW_BUDGET_SMARTREP_ACTUAL` (existing)

Source-of-truth views over the three detail tables. Joined via UNION ALL inside `VW_BUDGET_SR_ACC`. Not typically called directly from C#.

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
| `SP_INSERT_FILE_INFO_LOG` | `FILE_INFO` | `FILE_INFO_LOG`, then DELETE from `FILE_INFO` (via `SP_BUDGET_REMOVE_FILE_ID`) |
| `SP_BUDGET_REMOVE_FILE_ID` | `FILE_INFO` | DELETE from detail tables + `FILE_INFO` |
| `INSERT_EXPORT_LOG` | (none) | `EXPORT_LOG` |
| `GET_BUDGET_DATA` / `GET_ACTUAL_DATA` | `FORECASTDETAIL`, `BUDGET_DEPARTMENT_MAPPING`, `ACCOUNT`, `PROJECT` | (read-only) |
| `GET_ASSET_DATA` | `ASSETDETAIL` | (read-only) |
| `GET_CONTRACT_DATA` | `CONTRACTDETAIL` | (read-only) |
| `BAU_ASSET_SUMMARY` / `PROJECT_ASSET_SUMMARY` | `FORECASTDETAIL` | (read-only) |
| `PROJECT_GENARAL_PROPERTY` / `PROJECT_EXPENSES` | `ACCOUNT`, `BUDGETDETAIL`, `ACTUALDETAIL` | (read-only, dynamic SQL) |

---

**End of schema reference.** Update when DDL changes. Source of truth = the database; this file is a snapshot.
