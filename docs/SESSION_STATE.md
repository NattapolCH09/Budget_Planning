# Session state — 2026-06-02

> **Purpose:** Hand-off between chat sessions when context window is full.
> Read this first when resuming work — it captures recent decisions, the
> mental model in play, and what's still pending.

---

## What's just landed (Asset detail panel + Pre Budget concept)

### Architecture decision: Pre Budget is concept-stage

The "เพิ่มรายการทรัพย์สินทั่วไป" modal (`#preBudgetModal` in
Create.cshtml + Edit.cshtml) **does NOT** POST to `/api/pre-budget`.
That pipeline is concept-only — the table doesn't read it back, so
saves would look like nothing happened to the user.

Instead the save handler mirrors the legacy `saveAssetAddModal()` in
`wwwroot/js/pages/budget/wizard.js`:

```text
modal save → push to assetGroups[].items[] (in-memory, userAdded:true)
          → initAssetTable() rebuild
          → recalcAssetItem() for each item
          → restore expanded group state
```

When the real Pre Budget DB persistence lands (Phase 2F+), swap the
in-memory push for a POST + re-fetch path. Backend code already exists:

- `IPreBudgetRepository` (Application/Abstractions/)
- `OraclePreBudgetRepository` (Infrastructure/Persistence/Repositories/Budget/)
- `PreBudgetApiController` (Presentation/Controllers/Api/)
- `BudgetReviewActionHandler` promote hook (Application/Commands/Budget/)
- Domain entities: `PreBudgetEntry`, `AssetCategory`, `PreBudgetStatus`

### Model A allocation rule

For every new asset entry (Add) and every userAdded edit:
- `start_date.month` = the calendar month the budget lands in
- `start_date.year` = the column it lands under, via this field mapping:

| Field key | Year (when FY=2027) | Column in grid          |
|-----------|---------------------|-------------------------|
| `f0`      | 2026 (filing year)  | CURRENT → FORECAST      |
| `f1`      | 2027 (FY)           | REQUESTED → BUDGET      |
| `f2`      | 2028 (FY+1)         | PROJECTION → BUDGET     |
| `f3`      | 2029 (FY+2)         | PROJECTION → BUDGET     |

Code: `yearOffset = start_date.year - FILING_YEAR` then
`targetField = 'f' + yearOffset` (`'f1'/'f2'/'f3'`).

### FILING_YEAR is hardcoded — update when FY rolls

`FILING_YEAR = 2026` lives in **3 places**:
- `Views/Budget/Create.cshtml` (inline preBudgetModal save handler)
- `Views/Budget/Edit.cshtml` (inline preBudgetModal save handler)
- `wwwroot/js/pages/budget/wizard.js` (`ASSET_EDIT_FILING_YEAR` const,
  used by `openAssetEditModal` + `saveAssetEditModal`)

When FY rolls to 2028, bump all three to `2027` in lockstep.

### Asset table editability policy

| Row type     | f0 (FORECAST 2026) | f1/f2/f3 (BUDGET 27/28/29) | Edit modal |
|--------------|--------------------|----------------------------|------------|
| **Legacy**   | inline editable (unless CLOSE_MONTH locked) | read-only | name-only |
| **userAdded**| read-only          | read-only                  | full edit  |

Delete button shows only for userAdded — legacy items have edit-only
action (no delete, system data).

### Asset edit modal — replaced legacy 2-field markup

Old markup had ชื่อรายการ + อายุการใช้งาน (ไม่บังคับ).
New markup mirrors `preBudgetModal` exactly:
- หมวด (always disabled — changing category = move between groups,
  out of scope)
- ชื่อทรัพย์สินทั่วไป (always editable, optional, falls back to
  "ยังไม่ระบุ" on blank)
- วันเริ่ม (disabled for legacy, editable for userAdded)
- ระยะเวลา dropdown (disabled for legacy, editable for userAdded —
  populated from `ASSET_EDIT_DURATION_BY_CAT` based on selected
  category)
- วันสิ้นสุด (always readonly, auto-calculated)
- จำนวนเงิน (disabled for legacy, editable for userAdded)

Save handler in wizard.js: if legacy, update name only; if userAdded,
recompute months[] via Model A allocation.

### Duration ranges per category (official depreciation schedule)

Mapping lives in **3 places** (Create.cshtml, Edit.cshtml,
wizard.js `ASSET_EDIT_DURATION_BY_CAT`):

| Code     | Name                            | Years           |
|----------|---------------------------------|-----------------|
| 10604001 | เครื่องใช้สำนักงาน              | 5–10            |
| 10605001 | เฟอร์นิเจอร์ฯ                   | 5–10            |
| 10606001 | เครื่องคอมพิวเตอร์              | 3–5             |
| 10607001 | ส่วนปรับปรุงสัญญาเช่า           | 5–10            |
| 10608001 | ระบบสัญญาณเครือข่ายและไฟฟ้า     | 10 only         |
| 10609001 | โปรแกรมคอมพิวเตอร์              | 3–10            |

Validator `PreBudgetValidator.MaxDurationYears` bumped from 7 → 10
to match this schedule.

### Number input UX — uniform across all budget tables

- **Live caret-preserving comma format** — `formatBudgetInputLive(el)`
  helper in wizard.js, called from `oninput` on every `.budget-inp`
  + preBudgetModal/assetEditModal amount inputs.
- **Zero ⇒ blank placeholder** — `cellVal(v)` helper renders empty
  string when underlying value is 0, so placeholder "0.00" shows
  through. User can type a new number without first deleting "0.00".
- **inputmode="decimal"** on every numeric input — mobile keyboards
  open the digits-and-dot pad, not qwerty.
- **Font** — `.budget-inp` switched from `var(--font-mono)` (IBM Plex
  Mono) to `var(--font)` (regular sans) so numbers in the table
  match what's shown in the modal amount inputs. `font-variant-numeric:
  tabular-nums` retained so digit columns still align.

### Pre Budget modal styling — final spacing (Round 8)

After many rounds of fights:

| Token                                  | Final value |
|----------------------------------------|-------------|
| `.pb-section > .form-row` padding-top  | **12px**    |
| `.pb-section > .form-row` margin-bottom| **12px**    |
| `.pb-grid-2col` row-gap                | **12px**    |
| `.pb-grid-3col` row-gap                | **12px**    |
| `.pb-section` margin-bottom            | **16px**    |
| `.pb-section-title` margin-bottom      | **10px**    |
| Label-to-input gap                     | 10px        |

All under `.pre-budget-modal` scope so other modals aren't affected.
`!important` everywhere because margin-collapse + global `.form-row`
flex rule kept eating spacing. When tidying later, the `!important`s
can probably go.

### Form copy changes

| Before                       | After                                          |
|------------------------------|------------------------------------------------|
| "เพิ่มรายการ Asset"           | "เพิ่มรายการทรัพย์สินทั่วไป"                   |
| "ชื่อ Asset"                  | "ชื่อทรัพย์สินทั่วไป"                          |
| "บันทึก Pre Budget"           | "ยืนยัน"                                       |
| placeholder "(ไม่ระบุ)"       | placeholder "ยังไม่ระบุ"                       |
| fallback "(ไม่ระบุ)" on blank | fallback "ยังไม่ระบุ" on blank                 |

---

## DBA tasks still outstanding

Order doesn't matter — each is independent.

1. **GET_ACTUAL_DATA scalar subquery bug** (highest priority — blocks
   ConsolBau report). `PKG_BUDGET_SMARTREP_MANAGE.pck` line 1753 has
   `SELECT DISTINCT TO_NUMBER(PERIOD_YEAR) ... WHERE FORECAST_TYPE = 0`
   used as scalar subquery. Multiple FY rows with FORECAST_TYPE=0 →
   ORA-01427. Fix: change `DISTINCT` → `MAX()`, or change `=` → `IN`
   if showing all base-year actuals is desired.

2. **Pre Budget DURATION constraint** (only needed when Pre Budget API
   gets wired). Current `CK_BSREP_PRE_BUDGET_DURATION` allows
   `IN (3,4,5,6,7)`. Bump to `BETWEEN 3 AND 10` so the official
   schedule (10608001 = 10 years, 10609001 up to 10) doesn't trip the
   constraint.

3. **USER table needs ROLE column** (for User Permissions feature).
   `BUDGET_SMARTREP_USER` currently has no ROLE column. Need
   `ROLE VARCHAR2(20)` with CHECK `IN ('Drafter','Reviewer','Admin')`.

4. **Status constraints — 'Editing' value** (verify both have it).
   `CK_BSREP_REQ_STATUS` and `CK_BSR_HIS_TO_STS` need 'Editing' in the
   allowed list. User said done — re-confirm in case any env missed.

5. **Connection string — pool size** (for ORA-50000 prevention).
   Append `;Max Pool Size=200;Min Pool Size=5;Connection Timeout=30;`
   to the Oracle connection string in `appsettings.Development.json`
   and Production/Staging. Default Max Pool 100 trips when background
   Report job + UI traffic compete for connections.

---

## Files most recently touched

```
Views/Budget/Create.cshtml              — preBudgetModal markup, save handler, assetEditModal markup
Views/Budget/Edit.cshtml                — same as Create (mirror)
wwwroot/js/pages/budget/wizard.js       — formatBudgetInputLive helper, asset+brain table cell rendering,
                                          _bindInputs (main budget table), openAssetEditModal,
                                          saveAssetEditModal, ASSET_EDIT_DURATION_BY_CAT
wwwroot/css/pages/budget/create.css     — .pre-budget-modal padding/grid (R8), .budget-inp font
Budget.Tips.Application/Commands/Budget/PreBudgetValidator.cs — MaxDurationYears 7 → 10
```

---

## User memory rule reminder

The user's memory at the top of every chat says:
**"Session mode — Review + Prompt only"** — meaning Claude should
review code and write prompts, not directly edit files.

This session went into direct-edit mode after the user explicitly
asked Claude to fix things directly (round 5 of the modal spacing
fight). When starting a new session, the user should decide:

- **Keep direct-edit?** Tell Claude: "this session you can edit code
  directly, override the Review-Only rule"
- **Back to review + prompt?** Just open the session and the memory
  rule will apply automatically.

---

## Where to pick up

The Asset detail panel is now in a coherent state — Add + Edit modals
look the same, table is read-only where expected, numbers format
consistently. The remaining gap is the Pre Budget DB persistence
(`Phase 2F+`) — see "Pre Budget is concept-stage" above. The
in-memory state is enough for Step-2 wizard use but disappears on
page reload.

Other pending threads from earlier sessions (not all addressed here):

- Dashboard real-data wiring (still 100% mock per CLAUDE.md §7)
- Real Oracle persistence for `BudgetRequest` (still mock list)
- Department CRUD edge cases (Reorg history + name historical snapshots)
- Report generation (blocked by SP fix #1 above)
