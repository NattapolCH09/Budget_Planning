create or replace package PKG_BUDGET_SMARTREP_MANAGE as

PROCEDURE SELCET_MAX_SEQ (
    p_type_code  IN  VARCHAR2,
    p_id         OUT NUMBER,
    p_seq        OUT NUMBER
);

procedure SP_PERMISSION_ROLEDEPT_BUDGET(p_Result OUT NUMBER, p_UserID IN VARCHAR2) ;
procedure UPDATE_FLAG_SMARTREP_STG(p_type IN VARCHAR2);
procedure EXEC_SP_BUDGET_SMARTREP (p_type IN VARCHAR2);
PROCEDURE SP_TRUNCATE_TABLE (
    p_table IN VARCHAR2
);
PROCEDURE SP_BUDGET_SMARTREP_MAPPING(p_type IN VARCHAR2);
PROCEDURE SP_INSERT_BUDGET_DATA (i_data_record BUDGET_SMARTREP_BUDGETDETAIL%rowtype) ;
PROCEDURE SP_INSERT_ACTUAL_DATA (i_data_record BUDGET_SMARTREP_ACTUALDETAIL%rowtype) ;
PROCEDURE SP_INSERT_ADJUST_DATA (i_data_record BUDGET_SMARTREP_ADJUSTDETAIL%rowtype) ;
PROCEDURE SP_INSERT_FORECAST_DATA (i_data_record BUDGET_SMARTREP_FORECASTDETAIL%rowtype) ;
PROCEDURE SP_INSERT_ASSET_DATA (i_data_record BUDGET_SMARTREP_ASSETDETAIL%rowtype) ;
PROCEDURE SP_INSERT_CONTRACT_DATA (i_data_record BUDGET_SMARTREP_CONTRACTDETAIL%rowtype) ;
procedure SP_GET_DEPT_FORM_PRO_CODE (p_code IN VARCHAR2 ,p_Result OUT SYS_REFCURSOR) ;
PROCEDURE SP_CHECK_VALIDATE (
    p_type  IN VARCHAR2,
    p_cursor OUT SYS_REFCURSOR
);
PROCEDURE SP_CHECK_MASTERKEY_VALIDATE (
    p_type  IN VARCHAR2,
    p_cursor OUT SYS_REFCURSOR
);
PROCEDURE UPSERT_MASTER_KEY (p_type IN VARCHAR2);
procedure SP_INSERT_FILE_INFO_LOG(
  p_USER_ID VARCHAR2
  ,p_FILE_SEQ NUMBER
  ) ;
  PROCEDURE SP_BUDGET_REMOVE_FILE_ID(p_FILE_SEQ IN NUMBER);
  
PROCEDURE sp_search_budget_data (
  p_file_id    IN BUDGET_SMARTREP_FILE_INFO.FILE_ID%TYPE,
  p_type_code  IN BUDGET_SMARTREP_FILE_INFO.TYPE_CODE%TYPE,
  p_asof_start IN BUDGET_SMARTREP_FILE_INFO.EFFECTIVE_DATE%TYPE,
  p_asof_end   IN BUDGET_SMARTREP_FILE_INFO.EFFECTIVE_DATE%TYPE,
  p_result     OUT SYS_REFCURSOR
);

PROCEDURE BAU_ASSET_SUMMARY(
  p_result OUT SYS_REFCURSOR
);

PROCEDURE PROJECT_ASSET_SUMMARY(
  p_result OUT SYS_REFCURSOR
);


PROCEDURE GET_ALL_DEPT(
  p_result OUT SYS_REFCURSOR
);

PROCEDURE GET_ALL_ACC(
  p_result OUT SYS_REFCURSOR
);

PROCEDURE GET_ALL_PROJECT(
  p_result OUT SYS_REFCURSOR
);
PROCEDURE GET_BUDGET_DATA(
  p_budget_type IN VARCHAR2,
  p_result OUT SYS_REFCURSOR
);
PROCEDURE GET_ACTUAL_DATA(
  p_budget_type IN VARCHAR2,
  p_result OUT SYS_REFCURSOR
);

PROCEDURE GET_ASSET_DATA(
  p_result OUT SYS_REFCURSOR
);

PROCEDURE GET_CONTRACT_DATA(
  p_result OUT SYS_REFCURSOR
);
procedure SP_VALIDATE_ENTRY (p_dept IN VARCHAR2, p_code IN VARCHAR2, p_period IN NUMBER ,p_Result OUT SYS_REFCURSOR);


-- ============================================================
-- Web App procedures (added 2026-05-08)
-- Used exclusively by Budget.Tips ASP.NET Core MVC web app.
-- Read-only. Returns RefCursor.
-- ============================================================

PROCEDURE GET_DEPARTMENT_LIST_WEBAPP(
    p_result OUT SYS_REFCURSOR
);

PROCEDURE GET_PROJECT_LIST_WEBAPP(
    p_map_id      IN  NUMBER,
    p_budget_type IN  VARCHAR2,
    p_result      OUT SYS_REFCURSOR
);

PROCEDURE GET_PROJECT_BY_YEAR_WEBAPP(
    p_map_id      IN  NUMBER,
    p_budget_type IN  VARCHAR2,
    p_period_year IN  NUMBER,
    p_result      OUT SYS_REFCURSOR
);

PROCEDURE GET_BUDGET_DETAIL_WEBAPP(
    p_map_id       IN  NUMBER,
    p_project_code IN  VARCHAR2,
    p_period_year  IN  NUMBER,
    p_main_result  OUT SYS_REFCURSOR,
    p_brain_result OUT SYS_REFCURSOR,
    p_asset_result OUT SYS_REFCURSOR
);

PROCEDURE SP_CONFIRM_BUDGET_REQUEST(
    p_request_id   IN  NUMBER,
    p_file_id      IN  NUMBER,   -- C# ส่งมาหลังจาก INSERT FILE_INFO แล้ว
    p_rows_merged  OUT NUMBER    -- return จำนวน rows ที่ MERGE สำเร็จ
);

PROCEDURE SP_CREATE_PROJECT_WEBAPP (
    p_department_code IN  VARCHAR2,                 
    p_project_name    IN  VARCHAR2,                 
    p_fiscal_year     IN  NUMBER,                   
    p_budget_type     IN  VARCHAR2 DEFAULT 'Project',
    p_file_id         IN  NUMBER   DEFAULT 999999, 
    p_project_code    OUT VARCHAR2                 
);

END PKG_BUDGET_SMARTREP_MANAGE;
/
create or replace package body PKG_BUDGET_SMARTREP_MANAGE as
----------------------------------------------------------------------------------------------------------
PROCEDURE SELCET_MAX_SEQ (
    p_type_code  IN  VARCHAR2,
    p_id         OUT NUMBER,
    p_seq        OUT NUMBER
)
IS
BEGIN
    SELECT 
      NVL(MAX(FILE_ID), 0) + 1 p_id 
    INTO p_id
    FROM BUDGET_SMARTREP_FILE_INFO
    WHERE (UPPER(TYPE_CODE) = UPPER(p_type_code));
    
    SELECT 
      NVL(MAX(FILE_SEQ), 0) + 1 p_seq
    INTO p_seq
    FROM BUDGET_SMARTREP_FILE_INFO;


EXCEPTION
    WHEN OTHERS THEN
        p_id := 0;
        p_seq := 0;
        RAISE;
END;
----------------------------------------------------------------------------------------------------------
procedure SP_PERMISSION_ROLEDEPT_BUDGET(p_Result OUT NUMBER, p_UserID IN VARCHAR2) is
    CountData NUMBER;
BEGIN

    SELECT COUNT(*) INTO CountData
    FROM BUDGET_SMARTREP_ROLEDEPT
    WHERE UPPER(USER_NAME) = UPPER(p_UserID);

    IF CountData > 0 THEN
        p_Result := 1; -- Values are equal
    ELSE
        p_Result := 0; -- Values are not equal
    END IF;
END SP_PERMISSION_ROLEDEPT_BUDGET ;
----------------------------------------------------------------------------------------------------------

procedure SP_VALIDATE_ENTRY (p_dept IN VARCHAR2, p_code IN VARCHAR2, p_period IN NUMBER ,p_Result OUT SYS_REFCURSOR) is
BEGIN

    OPEN p_Result FOR
    SELECT CASE WHEN NVL((
      SELECT COUNT(*) 
      FROM (
        select 1
        from BUDGET_SMARTREP_FORECASTDETAIL t
             LEFT JOIN BUDGET_SMARTREP_ASSETDETAIL a ON t.file_id = a.file_id
             LEFT JOIN BUDGET_SMARTREP_CONTRACTDETAIL c ON t.file_id = c.file_id
        WHERE 
            UPPER(p_dept) = UPPER(t.DEPARTMENT_CODE)
            AND UPPER(p_code) = UPPER(t.PROJECT_CODE)
            AND t.FORECAST_TYPE = 0
        GROUP BY t.DEPARTMENT_CODE, t.PROJECT_CODE
        HAVING MAX(t.PERIOD_YEAR) = p_period
      )
    ), 0) > 0 THEN 1 ELSE 0 END AS p_Result
    FROM DUAL;

END SP_VALIDATE_ENTRY ;
----------------------------------------------------------------------------------------------------------

procedure SP_GET_DEPT_FORM_PRO_CODE (p_code IN VARCHAR2 ,p_Result OUT SYS_REFCURSOR) is
BEGIN

    OPEN p_Result FOR
    SELECT DEPARTMENT_CODE
    FROM BUDGET_SMARTREP_BUDGETDETAIL
    WHERE UPPER(PROJECT_CODE) = UPPER(p_code)
    GROUP BY DEPARTMENT_CODE;


END SP_GET_DEPT_FORM_PRO_CODE ;
----------------------------------------------------------------------------------------------------------

PROCEDURE SP_CHECK_VALIDATE (
    p_type  IN VARCHAR2,
    p_cursor OUT SYS_REFCURSOR
)
IS
    v_count INTEGER;
    v_duplicate INTEGER;
BEGIN

    SELECT COUNT(*)
    INTO v_count
    FROM (
        SELECT DISTINCT 1
        FROM BUDGET_SMARTREP_VALIDATE val
        LEFT JOIN BUDGET_SMARTREP_ACCOUNT acc ON acc.ACCOUNT_CODE = val.ACCOUNT_CODE
        LEFT JOIN BUDGET_SMARTREP_DEPARTMENT dep ON dep.DEPARTMENT_CODE = val.DEPARTMENT_CODE
        LEFT JOIN BUDGET_SMARTREP_PROJECT proj ON proj.PROJECT_CODE = val.PROJECT_CODE and proj.DEPARTMENT_CODE = val.DEPARTMENT_CODE
        WHERE acc.ACCOUNT_CODE IS NULL OR dep.DEPARTMENT_CODE IS NULL OR proj.PROJECT_CODE IS NULL
    );

    SELECT COUNT(*)
    INTO v_duplicate
    FROM (
        SELECT DISTINCT 
            COUNT(*) OVER (PARTITION BY 
                val.DEPARTMENT_CODE, 
                val.PROJECT_CODE, 
                val.ACCOUNT_CODE, 
                val.PERIOD_YEAR, 
                val.PERIOD_MONTH 
                ORDER BY val.DEPARTMENT_CODE) AS rn
        FROM BUDGET_SMARTREP_VALIDATE val
    ) s
    WHERE s.rn > 1;


    IF (v_count > 0 OR v_duplicate > 0) and UPPER(p_type) = 'BUDGET' THEN
        OPEN p_cursor FOR       
        /*SELECT DISTINCT val.department_code,val.project_code ,val.account_code,val.period_year,val.period_month,
               CASE
                 WHEN COUNT(*) OVER (PARTITION BY val.department_code,val.project_code ,val.account_code,val.period_year,val.period_month) > 1 THEN 'This row is duplicate.' || CHR(13) || CHR(10)
                 ELSE ''
               END ||
               CASE
                   WHEN acc.ACCOUNT_CODE IS NULL THEN 'ACCOUNT_CODE must contain values and is available in the system.' || CHR(13) || CHR(10)
                   ELSE ''
               END ||
               CASE
                   WHEN dep.DEPARTMENT_CODE IS NULL THEN 'DEPARTMENT_CODE must contain values and is available in the system.' || CHR(13) || CHR(10)
                   ELSE ''
               END ||
               CASE
                   WHEN proj.PROJECT_CODE IS NULL THEN 'PROJECT_CODE must contain values and is available in the system.' || CHR(13) || CHR(10)
               END AS "Remarks"
        FROM BUDGET_SMARTREP_VALIDATE val
        LEFT JOIN BUDGET_SMARTREP_ACCOUNT acc ON acc.ACCOUNT_CODE = val.ACCOUNT_CODE
        LEFT JOIN BUDGET_SMARTREP_DEPARTMENT dep ON dep.DEPARTMENT_CODE = val.DEPARTMENT_CODE
        LEFT JOIN BUDGET_SMARTREP_PROJECT proj ON proj.PROJECT_CODE = val.PROJECT_CODE and proj.DEPARTMENT_CODE = val.DEPARTMENT_CODE;*/
        
        WITH VAL AS (
          SELECT v.*,
                 COUNT(*) OVER (
                   PARTITION BY v.department_code, v.project_code, v.account_code, v.period_year, v.period_month
                 ) AS dup_cnt
          FROM BUDGET_SMARTREP_VALIDATE v
        )
        SELECT
            val.department_code,
            val.project_code,
            val.account_code,
            val.period_year,
            val.period_month,
            CASE
              WHEN val.dup_cnt > 1 THEN 'This row is duplicate.' || CHR(13) || CHR(10)
              ELSE ''
            END ||
            CASE
              WHEN acc.account_code IS NULL THEN 'ACCOUNT_CODE must contain values and is available in the system.' || CHR(13) || CHR(10)
              ELSE ''
            END ||
            CASE
              WHEN mapp.dept_code IS NULL THEN 'DEPARTMENT_CODE must contain values and is available in the system.' || CHR(13) || CHR(10)
              ELSE ''
            END ||
            CASE
              WHEN NOT EXISTS (
                SELECT 1
                FROM BUDGET_SMARTREP_PROJECT p
                WHERE p.project_code = val.project_code
                  AND (
                       /* 1) ผ่านแบบตรง ๆ (ถ้าคุณไม่ต้องการ ให้ลบ OR บล็อกนี้ทิ้ง) */
                       p.department_code = val.department_code
                       OR
                       /* 2) ผ่านแบบ map-group: อยู่ MAP_ID เดียวกัน */
                       p.department_code IN (
                         SELECT d2.dept_code
                         FROM BUDGET_SMARTREP_DEPT_MAP_DTL d2
                         WHERE d2.map_id = mapp.map_id
                           AND d2.current_flag = 1
                           AND TRUNC(SYSDATE) BETWEEN d2.effective_start_date AND d2.effective_end_date
                       )
                  )
              )
              THEN 'PROJECT_CODE must contain values and is available in the system.' || CHR(13) || CHR(10)
            END AS "Remarks"
        FROM VAL val
        LEFT JOIN BUDGET_SMARTREP_ACCOUNT acc
          ON acc.account_code = val.account_code

        LEFT JOIN BUDGET_SMARTREP_DEPARTMENT dep
          ON dep.department_code = val.department_code

        LEFT JOIN BUDGET_SMARTREP_DEPT_MAP_DTL mapp
          ON mapp.dept_code = val.department_code
         AND mapp.current_flag = 1
         AND TRUNC(SYSDATE) BETWEEN mapp.effective_start_date AND mapp.effective_end_date;

    ELSIF v_count > 0 and (UPPER(p_type) = 'ACTUAL' OR  UPPER(p_type) = 'ADJUST') THEN
        OPEN p_cursor FOR       
        SELECT DISTINCT val.*,
              CASE
                WHEN acc.account_code IS NULL THEN 'ACCOUNT_CODE must contain values and is available in the system.' || CHR(13) || CHR(10)
                ELSE ''
              END ||
              CASE
                WHEN mapp.dept_code IS NULL THEN 'DEPARTMENT_CODE must contain values and is available in the system.' || CHR(13) || CHR(10)
                ELSE ''
              END ||
              CASE
                WHEN NOT EXISTS (
                  SELECT 1
                  FROM BUDGET_SMARTREP_PROJECT p
                  WHERE p.project_code = val.project_code
                    AND (
                         /* 1) ผ่านแบบตรง ๆ (ถ้าคุณไม่ต้องการ ให้ลบ OR บล็อกนี้ทิ้ง) */
                         p.department_code = val.department_code
                         OR
                         /* 2) ผ่านแบบ map-group: อยู่ MAP_ID เดียวกัน */
                         p.department_code IN (
                           SELECT d2.dept_code
                           FROM BUDGET_SMARTREP_DEPT_MAP_DTL d2
                           WHERE d2.map_id = mapp.map_id
                             AND d2.current_flag = 1
                             AND TRUNC(SYSDATE) BETWEEN d2.effective_start_date AND d2.effective_end_date
                         )
                    )
                )
                THEN 'PROJECT_CODE must contain values and is available in the system.' || CHR(13) || CHR(10)
              END AS "Remarks"
        FROM BUDGET_SMARTREP_VALIDATE val
        LEFT JOIN BUDGET_SMARTREP_ACCOUNT acc
          ON acc.account_code = val.account_code

        LEFT JOIN BUDGET_SMARTREP_DEPARTMENT dep
          ON dep.department_code = val.department_code

        LEFT JOIN BUDGET_SMARTREP_DEPT_MAP_DTL mapp
          ON mapp.dept_code = val.department_code
         AND mapp.current_flag = 1
         AND TRUNC(SYSDATE) BETWEEN mapp.effective_start_date AND mapp.effective_end_date;
    /*ELSE
        OPEN p_cursor FOR 
         SELECT 
           NULL AS DEPARTMENT_CODE ,NULL AS PROJECT_CODE,NULL AS ACCOUNT_CODE,NULL AS PERIOD_YEAR,NULL AS PERIOD_MONTH,NULL AS BASE_AMOUNT,NULL AS "Remarks"
         FROM DUAL WHERE 1 = 0;*/
    END IF;

END SP_CHECK_VALIDATE;

---------------------------------------------------------------------------------------------------------------------
PROCEDURE SP_CHECK_MASTERKEY_VALIDATE (
    p_type  IN VARCHAR2,
    p_cursor OUT SYS_REFCURSOR
)
IS
    v_count_key INTEGER;
    v_count_acc INTEGER;
    v_duplicate_proj INTEGER;
    v_duplicate_dept INTEGER;
    v_duplicate_acc INTEGER;

BEGIN
  
 SELECT COUNT(*) 
 INTO v_count_key 
 FROM BUDGET_SMARTREP_PRODEPT_TMP
 WHERE PROJECT_CODE IS NULL OR 
       PROJECT_NAME IS NULL OR  
       DEPARTMENT_CODE IS NULL OR 
       BUDGET_TYPE IS NULL  ;
       
 SELECT COUNT(*) 
 INTO v_count_acc 
 FROM BUDGET_SMARTREP_ACCOUNT_TMP
 WHERE ACCOUNT_CODE IS NULL OR 
       ACCOUNT_NAME IS NULL OR  
       GROUP_TYPE IS NULL OR 
       ACCOUNT_INDEX IS NULL  ;
       
 SELECT COUNT(*)
 INTO v_duplicate_proj
    FROM (
        SELECT DISTINCT 
            COUNT(*) OVER (PARTITION BY 
                val.PROJECT_CODE, 
                val.PROJECT_NAME
                ORDER BY val.PROJECT_CODE) AS rn
        FROM BUDGET_SMARTREP_PRODEPT_TMP val
    ) s
    WHERE s.rn > 1;

 SELECT COUNT(*)
 INTO v_duplicate_dept
    FROM (
        SELECT DISTINCT 
            COUNT(*) OVER (PARTITION BY 
                val.DEPARTMENT_CODE, 
                val.DEPARTMENT_NAME
                ORDER BY val.DEPARTMENT_CODE) AS rn
        FROM BUDGET_SMARTREP_PRODEPT_TMP val
    ) s
    WHERE s.rn > 1;
    
 SELECT COUNT(*)
 INTO v_duplicate_acc
    FROM (
        SELECT DISTINCT 
            COUNT(*) OVER (PARTITION BY 
                val.ACCOUNT_CODE, 
                val.ACCOUNT_NAME
                ORDER BY val.ACCOUNT_CODE) AS rn
        FROM BUDGET_SMARTREP_ACCOUNT_TMP val
    ) s
    WHERE s.rn > 1;
       
  IF (UPPER(p_type) = 'KEY' and (v_count_key > 0 OR v_duplicate_proj > 0 OR v_duplicate_dept > 0)) THEN
      OPEN p_cursor FOR       
      SELECT DISTINCT tmp.* ,
               CASE
                 WHEN COUNT(*) OVER (PARTITION BY PROJECT_CODE , PROJECT_NAME) > 1 THEN 'This PROJECT_CODE has a different PROJECT_NAME.' || CHR(13) || CHR(10)
                 ELSE ''
               END ||
               CASE
                 WHEN COUNT(*) OVER (PARTITION BY DEPARTMENT_CODE , DEPARTMENT_NAME) > 1 THEN 'This DEPARTMENT_CODE has a different DEPARTMENT_NAME.' || CHR(13) || CHR(10)
                 ELSE ''
               END ||
               CASE
                   WHEN PROJECT_CODE IS NULL THEN 'PROJECT_CODE must contain values.' || CHR(13) || CHR(10)
                   ELSE ''
               END ||
               CASE
                   WHEN PROJECT_NAME IS NULL THEN 'PROJECT_NAME must contain values.' || CHR(13) || CHR(10)
                   ELSE ''
               END ||
               CASE
                   WHEN DEPARTMENT_CODE IS NULL THEN 'DEPARTMENT_CODE must contain values.' || CHR(13) || CHR(10)
                   ELSE ''
               END ||
               CASE
                   WHEN DEPARTMENT_NAME IS NULL THEN 'DEPARTMENT_NAME must contain values.' || CHR(13) || CHR(10)
                   ELSE ''
               END ||
               CASE
                   WHEN BUDGET_TYPE IS NULL THEN 'BUDGET_TYPE must contain values.' || CHR(13) || CHR(10)
               END AS REMARKS
      FROM BUDGET_SMARTREP_PRODEPT_TMP tmp;
  ELSIF (UPPER(p_type) = 'ACCOUNT' and (v_count_acc > 0 OR  v_duplicate_acc > 0)) THEN
      OPEN p_cursor FOR   
         SELECT DISTINCT tmp.* ,
               CASE
                 WHEN COUNT(*) OVER (PARTITION BY ACCOUNT_CODE, ACCOUNT_NAME) > 1 THEN 'This ACCOUNT_CODE has a different ACCOUNT_NAME.' || CHR(13) || CHR(10)
                 ELSE ''
               END ||
               CASE
                   WHEN ACCOUNT_CODE IS NULL THEN 'ACCOUNT_CODE must contain values.' || CHR(13) || CHR(10)
                   ELSE ''
               END ||
               CASE
                   WHEN ACCOUNT_NAME IS NULL THEN 'ACCOUNT_NAME must contain values.' || CHR(13) || CHR(10)
                   ELSE ''
               END ||
               CASE
                   WHEN GROUP_TYPE IS NULL THEN 'GROUP_TYPE must contain values.' || CHR(13) || CHR(10)
                   ELSE ''
               END ||
               CASE
                   WHEN ACCOUNT_INDEX IS NULL THEN 'ACCOUNT_INDEX must contain values.' || CHR(13) || CHR(10)
               END AS REMARKS
      FROM BUDGET_SMARTREP_ACCOUNT_TMP tmp;
       
  END IF;
END SP_CHECK_MASTERKEY_VALIDATE;
----------------------------------------------------------------------------------------------------------
PROCEDURE SP_TRUNCATE_TABLE (
    p_table IN VARCHAR2
)
IS
BEGIN
    IF p_table = 'BUDGET_SMARTREP_VALIDATE' THEN
       EXECUTE IMMEDIATE 'TRUNCATE TABLE BUDGET_SMARTREP_VALIDATE';
    
    ELSIF p_table = 'BUDGET_SMARTREP_ACCOUNT_TMP' THEN
          EXECUTE IMMEDIATE 'TRUNCATE TABLE BUDGET_SMARTREP_ACCOUNT_TMP';
    
    ELSIF p_table = 'BUDGET_SMARTREP_ROLEDEPT_TMP' THEN
          EXECUTE IMMEDIATE 'TRUNCATE TABLE BUDGET_SMARTREP_ROLEDEPT_TMP';
    
    ELSIF p_table = 'BUDGET_SMARTREP_PRODEPT_TMP' THEN
          EXECUTE IMMEDIATE 'TRUNCATE TABLE BUDGET_SMARTREP_PRODEPT_TMP';
    
    ELSIF p_table = 'BUDGET_SMARTREP_FORECAST_TMP' THEN    
          EXECUTE IMMEDIATE 'TRUNCATE TABLE BUDGET_SMARTREP_FORECAST_TMP';
          
    ELSIF p_table = 'BUDGET_SMARTREP_ASSET_TMP' THEN
          EXECUTE IMMEDIATE 'TRUNCATE TABLE BUDGET_SMARTREP_ASSET_TMP';
          
    ELSIF p_table = 'BUDGET_SMARTREP_CONTRACT_TMP' THEN
          EXECUTE IMMEDIATE 'TRUNCATE TABLE BUDGET_SMARTREP_CONTRACT_TMP';      
          
    ELSIF p_table = 'BUDGET_DEPARTMENT_MAPPING_TMP' THEN
          EXECUTE IMMEDIATE 'TRUNCATE TABLE BUDGET_DEPARTMENT_MAPPING_TMP';                  
                    
    END IF;

END SP_TRUNCATE_TABLE;
----------------------------------------------------------------------------------------------------------
PROCEDURE SP_BUDGET_SMARTREP_MAPPING(p_type IN VARCHAR2)
IS
  v_data_record_bud BUDGET_SMARTREP_BUDGETDETAIL%rowtype;
  v_data_record_adj BUDGET_SMARTREP_ADJUSTDETAIL%rowtype;
  v_data_record_act BUDGET_SMARTREP_ACTUALDETAIL%rowtype;
  v_data_record_for BUDGET_SMARTREP_FORECASTDETAIL%rowtype;
  v_data_record_con BUDGET_SMARTREP_CONTRACTDETAIL%rowtype;
  v_data_record_ass BUDGET_SMARTREP_ASSETDETAIL%rowtype;
  v_data_record_map BUDGET_DEPARTMENT_MAPPING%rowtype;
BEGIN
    IF UPPER(p_type) = 'BUDGET' THEN 
      FOR d_data in
        ( 
         
        SELECT 
          FILE_ID, 
          DEPARTMENT_CODE,
          PROJECT_CODE, 
          ACCOUNT_CODE, 
          PERIOD_YEAR, 
          PERIOD_MONTH, 
          round(BASE_AMOUNT, 2)  as BUDGET_AMOUNT
         
        FROM BUDGET_SMARTREP_STG
        WHERE CURRENT_FLAG = 1
        AND UPPER(TYPE_CODE) = UPPER(p_type)
        )
        LOOP
        v_data_record_bud.FILE_ID             := d_data.FILE_ID;
        v_data_record_bud.DEPARTMENT_CODE     := d_data.DEPARTMENT_CODE;
        v_data_record_bud.PROJECT_CODE        := d_data.PROJECT_CODE;
        v_data_record_bud.ACCOUNT_CODE        := d_data.ACCOUNT_CODE;
        v_data_record_bud.PERIOD_YEAR         := d_data.PERIOD_YEAR;
        v_data_record_bud.PERIOD_MONTH        := d_data.PERIOD_MONTH;
        v_data_record_bud.BUDGET_AMOUNT       := d_data.BUDGET_AMOUNT;
        
        SP_INSERT_BUDGET_DATA(v_data_record_bud);

    END LOOP;
 
      
    ELSIF  UPPER(p_type) = 'ACTUAL' THEN    
       /* FOR d_data in
          (
          
          SELECT FILE_ID,
                 DEPARTMENT_CODE,
                 PROJECT_CODE, 
                 ACCOUNT_CODE, 
                 PERIOD_YEAR, 
                 PERIOD_MONTH, 
                 SUM(BASE_AMOUNT) ACTUAL_AMOUNT FROM (
          SELECT 
            FILE_ID, 
            CASE WHEN UPPER(DEPARTMENT_CODE) IN ('ACC','PTP') THEN 'Dummy' 
                ELSE DEPARTMENT_CODE
            END AS DEPARTMENT_CODE , 
            PROJECT_CODE, 
            ACCOUNT_CODE, 
            PERIOD_YEAR, 
            PERIOD_MONTH, 
            BASE_AMOUNT      
          FROM BUDGET_SMARTREP_STG
          WHERE CURRENT_FLAG = 1
          AND UPPER(TYPE_CODE) =  UPPER(p_type)
          ) m
          GROUP BY FILE_ID, DEPARTMENT_CODE, PROJECT_CODE, ACCOUNT_CODE, PERIOD_YEAR, PERIOD_MONTH
          

          )
          LOOP
          v_data_record_act.FILE_ID             := d_data.FILE_ID;
          v_data_record_act.DEPARTMENT_CODE     := d_data.DEPARTMENT_CODE;
          v_data_record_act.PROJECT_CODE        := d_data.PROJECT_CODE;
          v_data_record_act.ACCOUNT_CODE        := d_data.ACCOUNT_CODE;
          v_data_record_act.PERIOD_YEAR         := d_data.PERIOD_YEAR;
          v_data_record_act.PERIOD_MONTH        := d_data.PERIOD_MONTH;
          v_data_record_act.ACTUAL_AMOUNT       := d_data.ACTUAL_AMOUNT;
          
          SP_INSERT_ACTUAL_DATA(v_data_record_act);
         END LOOP;
     */
           MERGE INTO BUDGET_SMARTREP_ACTUALDETAIL tgt
            USING (
              SELECT 
                MAX(FILE_ID) AS FILE_ID,
                CASE 
                  WHEN UPPER(DEPARTMENT_CODE) IN ('ACC','PTP') THEN 'Dummy' 
                  ELSE DEPARTMENT_CODE 
                END AS DEPARTMENT_CODE,
                PROJECT_CODE,
                ACCOUNT_CODE,
                PERIOD_YEAR,
                PERIOD_MONTH,
                SUM(BASE_AMOUNT) AS ACTUAL_AMOUNT
              FROM BUDGET_SMARTREP_STG
              WHERE UPPER(TYPE_CODE) = UPPER(p_type)
              GROUP BY 
                CASE 
                  WHEN UPPER(DEPARTMENT_CODE) IN ('ACC','PTP') THEN 'Dummy' 
                  ELSE DEPARTMENT_CODE 
                END,
                PROJECT_CODE,
                ACCOUNT_CODE,
                PERIOD_YEAR,
                PERIOD_MONTH
            ) src
            ON (
              tgt.DEPARTMENT_CODE = src.DEPARTMENT_CODE AND
              tgt.PROJECT_CODE = src.PROJECT_CODE AND
              tgt.ACCOUNT_CODE = src.ACCOUNT_CODE AND
              tgt.PERIOD_YEAR = src.PERIOD_YEAR AND
              tgt.PERIOD_MONTH = src.PERIOD_MONTH 
            )
            WHEN MATCHED THEN
              UPDATE SET tgt.ACTUAL_AMOUNT = src.ACTUAL_AMOUNT
            WHEN NOT MATCHED THEN
              INSERT (
                FILE_ID,
                DEPARTMENT_CODE,
                PROJECT_CODE,
                ACCOUNT_CODE,
                PERIOD_YEAR,
                PERIOD_MONTH,
                ACTUAL_AMOUNT
              )
              VALUES (
                src.FILE_ID,
                src.DEPARTMENT_CODE,
                src.PROJECT_CODE,
                src.ACCOUNT_CODE,
                src.PERIOD_YEAR,
                src.PERIOD_MONTH,
                src.ACTUAL_AMOUNT
              );

     ELSIF  UPPER(p_type) = 'ADJUST' THEN    
        FOR d_data in
      (
      
        SELECT 
          FILE_ID, 
          DEPARTMENT_CODE,
          PROJECT_CODE, 
          ACCOUNT_CODE, 
          PERIOD_YEAR, 
          PERIOD_MONTH, 
          round(BASE_AMOUNT, 2)  as ADJUST_AMOUNT
         
        FROM BUDGET_SMARTREP_STG
        WHERE CURRENT_FLAG = 1
        AND UPPER(TYPE_CODE) = UPPER(p_type)
        )
        LOOP
        v_data_record_adj.FILE_ID             := d_data.FILE_ID;
        v_data_record_adj.DEPARTMENT_CODE     := d_data.DEPARTMENT_CODE;
        v_data_record_adj.PROJECT_CODE        := d_data.PROJECT_CODE;
        v_data_record_adj.ACCOUNT_CODE        := d_data.ACCOUNT_CODE;
        v_data_record_adj.PERIOD_YEAR         := d_data.PERIOD_YEAR;
        v_data_record_adj.PERIOD_MONTH        := d_data.PERIOD_MONTH;
        v_data_record_adj.ADJUST_AMOUNT       := d_data.ADJUST_AMOUNT;
        
        SP_INSERT_ADJUST_DATA(v_data_record_adj);
     END LOOP;
     ELSIF  UPPER(p_type) = 'FORECAST' THEN    
        FOR d_data in
        (
        
          SELECT 
            FILE_ID,
            DEPARTMENT_CODE,
            PROJECT_CODE,
            PROJECT_NAME,
            ACCOUNT_CODE,
            PERIOD_YEAR,
            PERIOD_MONTH,
            FORECAST_TYPE,
            round(FORECAST_BUDGET, 2)  as FORECAST_BUDGET,
            round(FORECAST_AMOUNT, 2)  as FORECAST_AMOUNT
           
          FROM BUDGET_SMARTREP_FORECAST_TMP
          )
          LOOP
          v_data_record_for.FILE_ID             := d_data.FILE_ID;
          v_data_record_for.DEPARTMENT_CODE     := d_data.DEPARTMENT_CODE;
          v_data_record_for.PROJECT_CODE        := d_data.PROJECT_CODE;
          v_data_record_for.PROJECT_NAME        := d_data.PROJECT_NAME;
          v_data_record_for.ACCOUNT_CODE        := d_data.ACCOUNT_CODE;
          v_data_record_for.PERIOD_YEAR         := d_data.PERIOD_YEAR;
          v_data_record_for.PERIOD_MONTH        := d_data.PERIOD_MONTH;
          v_data_record_for.FORECAST_TYPE       := d_data.FORECAST_TYPE;
          v_data_record_for.FORECAST_BUDGET     := d_data.FORECAST_BUDGET;
          v_data_record_for.FORECAST_AMOUNT     := d_data.FORECAST_AMOUNT;
          
          SP_INSERT_FORECAST_DATA(v_data_record_for);
       END LOOP;
       FOR d_data in
          (
          
            SELECT 
              FILE_ID, 
              DEPARTMENT_CODE,
              PROJECT_CODE, 
              ACCOUNT_CODE, 
              PERIOD_YEAR, 
              PERIOD_MONTH, 
              FORECAST_TYPE,
              round(FORECAST_AMOUNT, 2)  as FORECAST_AMOUNT,
              ASSET_SUB_TYPE ,
              ASSET_LIFESPAN_Y
            
            FROM BUDGET_SMARTREP_ASSET_TMP
            )
            LOOP
            v_data_record_ass.FILE_ID             := d_data.FILE_ID;
            v_data_record_ass.DEPARTMENT_CODE     := d_data.DEPARTMENT_CODE;
            v_data_record_ass.PROJECT_CODE        := d_data.PROJECT_CODE;
            v_data_record_ass.ACCOUNT_CODE        := d_data.ACCOUNT_CODE;
            v_data_record_ass.PERIOD_YEAR         := d_data.PERIOD_YEAR;
            v_data_record_ass.PERIOD_MONTH        := d_data.PERIOD_MONTH;
            v_data_record_ass.FORECAST_TYPE       := d_data.FORECAST_TYPE;
            v_data_record_ass.FORECAST_AMOUNT     := d_data.FORECAST_AMOUNT;
            v_data_record_ass.ASSET_SUB_TYPE      := d_data.ASSET_SUB_TYPE;
            v_data_record_ass.ASSET_LIFESPAN_Y    := d_data.ASSET_LIFESPAN_Y;
                       
            SP_INSERT_ASSET_DATA(v_data_record_ass);
         END LOOP;
           FOR d_data in
            (
            
              SELECT 
                FILE_ID, 
                DEPARTMENT_CODE,
                PROJECT_CODE, 
                ACCOUNT_CODE, 
                PERIOD_YEAR, 
                PERIOD_MONTH, 
                FORECAST_TYPE,
                round(FORECAST_BUDGET, 2)  as FORECAST_BUDGET,
                round(FORECAST_AMOUNT, 2)  as FORECAST_AMOUNT,
                CONTRACT_TYPE               ,
                CONTRACT_SUB_TYPE           ,
                CONTRACT_START_DATE         ,
                CONTRACT_END_DATE           ,
                CONTRACT_DURATION_Y         ,
                CONTRACT_TOTAL_VALUE  
               
              FROM BUDGET_SMARTREP_CONTRACT_TMP
              )
              LOOP
              v_data_record_con.FILE_ID             := d_data.FILE_ID;
              v_data_record_con.DEPARTMENT_CODE     := d_data.DEPARTMENT_CODE;
              v_data_record_con.PROJECT_CODE        := d_data.PROJECT_CODE;
              v_data_record_con.ACCOUNT_CODE        := d_data.ACCOUNT_CODE;
              v_data_record_con.PERIOD_YEAR         := d_data.PERIOD_YEAR;
              v_data_record_con.PERIOD_MONTH        := d_data.PERIOD_MONTH;
              v_data_record_con.FORECAST_TYPE       := d_data.FORECAST_TYPE;
              v_data_record_con.FORECAST_AMOUNT     := d_data.FORECAST_AMOUNT;
              v_data_record_con.FORECAST_BUDGET     := d_data.FORECAST_BUDGET; 
              v_data_record_con.CONTRACT_TYPE       := d_data.CONTRACT_TYPE       ;
              v_data_record_con.CONTRACT_SUB_TYPE   := d_data.CONTRACT_SUB_TYPE   ;
              v_data_record_con.CONTRACT_START_DATE := d_data.CONTRACT_START_DATE ;
              v_data_record_con.CONTRACT_END_DATE   := d_data.CONTRACT_END_DATE   ;
              v_data_record_con.CONTRACT_DURATION_Y := d_data.CONTRACT_DURATION_Y ;
              v_data_record_con.CONTRACT_TOTAL_VALUE:= d_data.CONTRACT_TOTAL_VALUE;
           
              SP_INSERT_CONTRACT_DATA(v_data_record_con);
           END LOOP;
     
     ELSIF  UPPER(p_type) = 'MAPPING' THEN  
       
      MERGE INTO BUDGET_DEPARTMENT_MAPPING tgt
      USING (
          SELECT 
              MAX(FILE_ID) AS FILE_ID,
              OLD_DEPARTMENT_CODE,
              OLD_DEPARTMENT_NAME,
              NEW_DEPARTMENT_CODE,
              NEW_DEPARTMENT_NAME,
              YEAR,
              MAX(CREATED_AT) AS CREATED_AT
          FROM BUDGET_DEPARTMENT_MAPPING_TMP
          GROUP BY
              OLD_DEPARTMENT_CODE,
              OLD_DEPARTMENT_NAME,
              NEW_DEPARTMENT_CODE,
              NEW_DEPARTMENT_NAME,
              YEAR
      ) src
      ON (
          tgt.OLD_DEPARTMENT_CODE = src.OLD_DEPARTMENT_CODE
          AND tgt.NEW_DEPARTMENT_CODE = src.NEW_DEPARTMENT_CODE
          AND tgt.YEAR = src.YEAR
      )
      WHEN MATCHED THEN
          UPDATE SET 
              tgt.OLD_DEPARTMENT_NAME = src.OLD_DEPARTMENT_NAME,
              tgt.NEW_DEPARTMENT_NAME = src.NEW_DEPARTMENT_NAME,
              tgt.FILE_ID = src.FILE_ID,
              tgt.CREATED_AT = src.CREATED_AT
      WHEN NOT MATCHED THEN
          INSERT (
              FILE_ID,
              OLD_DEPARTMENT_CODE,
              OLD_DEPARTMENT_NAME,
              NEW_DEPARTMENT_CODE,
              NEW_DEPARTMENT_NAME,
              YEAR,
              CREATED_AT
          )
          VALUES (
              src.FILE_ID,
              src.OLD_DEPARTMENT_CODE,
              src.OLD_DEPARTMENT_NAME,
              src.NEW_DEPARTMENT_CODE,
              src.NEW_DEPARTMENT_NAME,
              src.YEAR,
              src.CREATED_AT
          );


     END IF;
    
END SP_BUDGET_SMARTREP_MAPPING;

----------------------------------------------------------------------------------------------------------
PROCEDURE SP_INSERT_BUDGET_DATA (i_data_record BUDGET_SMARTREP_BUDGETDETAIL%rowtype) 
IS
BEGIN
  INSERT INTO  BUDGET_SMARTREP_BUDGETDETAIL(
      FILE_ID, 
      DEPARTMENT_CODE, 
      PROJECT_CODE, 
      ACCOUNT_CODE, 
      PERIOD_YEAR, 
      PERIOD_MONTH, 
      BUDGET_AMOUNT
  ) VALUES (    
   i_data_record.FILE_ID,         
   i_data_record.DEPARTMENT_CODE, 
   i_data_record.PROJECT_CODE,    
   i_data_record.ACCOUNT_CODE,    
   i_data_record.PERIOD_YEAR,     
   i_data_record.PERIOD_MONTH,    
   i_data_record.BUDGET_AMOUNT   
  );
END SP_INSERT_BUDGET_DATA; 
----------------------------------------------------------------------------------------------------------
PROCEDURE SP_INSERT_ACTUAL_DATA (i_data_record BUDGET_SMARTREP_ACTUALDETAIL%rowtype) 
IS
BEGIN
  INSERT INTO  BUDGET_SMARTREP_ACTUALDETAIL(
      FILE_ID, 
      DEPARTMENT_CODE, 
      PROJECT_CODE, 
      ACCOUNT_CODE, 
      PERIOD_YEAR, 
      PERIOD_MONTH, 
      ACTUAL_AMOUNT
  ) VALUES (     
   i_data_record.FILE_ID,         
   i_data_record.DEPARTMENT_CODE, 
   i_data_record.PROJECT_CODE,    
   i_data_record.ACCOUNT_CODE,    
   i_data_record.PERIOD_YEAR,     
   i_data_record.PERIOD_MONTH,    
   i_data_record.ACTUAL_AMOUNT   
  );
END SP_INSERT_ACTUAL_DATA; 
----------------------------------------------------------------------------------------------------------
PROCEDURE SP_INSERT_ADJUST_DATA (i_data_record BUDGET_SMARTREP_ADJUSTDETAIL%rowtype) 
IS
BEGIN
  INSERT INTO  BUDGET_SMARTREP_ADJUSTDETAIL(
      FILE_ID, 
      DEPARTMENT_CODE, 
      PROJECT_CODE, 
      ACCOUNT_CODE, 
      PERIOD_YEAR, 
      PERIOD_MONTH, 
      ADJUST_AMOUNT
  ) VALUES (     
   i_data_record.FILE_ID,         
   i_data_record.DEPARTMENT_CODE, 
   i_data_record.PROJECT_CODE,    
   i_data_record.ACCOUNT_CODE,    
   i_data_record.PERIOD_YEAR,     
   i_data_record.PERIOD_MONTH,    
   i_data_record.ADJUST_AMOUNT   
  );
END SP_INSERT_ADJUST_DATA; 
/*
----------------------------------------------------------------------------------------------------------
PROCEDURE SP_INSERT_FORECAST_DATA (i_data_record BUDGET_SMARTREP_FORECASTDETAIL%rowtype) 
IS
BEGIN
  INSERT INTO  BUDGET_SMARTREP_FORECASTDETAIL(
      FILE_ID, 
      DEPARTMENT_CODE, 
      PROJECT_CODE, 
      PROJECT_NAME, 
      ACCOUNT_CODE, 
      PERIOD_YEAR, 
      PERIOD_MONTH, 
      FORECAST_TYPE,
      FORECAST_BUDGET,
      FORECAST_AMOUNT
  ) VALUES (     
   i_data_record.FILE_ID          ,
   i_data_record.DEPARTMENT_CODE  ,
   i_data_record.PROJECT_CODE     ,
   i_data_record.PROJECT_NAME     ,
   i_data_record.ACCOUNT_CODE     ,
   i_data_record.PERIOD_YEAR      ,
   i_data_record.PERIOD_MONTH     ,
   i_data_record.FORECAST_TYPE    ,
   i_data_record.FORECAST_BUDGET  ,
   i_data_record.FORECAST_AMOUNT
  );
END SP_INSERT_FORECAST_DATA; 
----------------------------------------------------------------------------------------------------------
PROCEDURE SP_INSERT_ASSET_DATA (i_data_record BUDGET_SMARTREP_ASSETDETAIL%rowtype) 
IS
BEGIN
  INSERT INTO  BUDGET_SMARTREP_ASSETDETAIL(
      FILE_ID, 
      DEPARTMENT_CODE, 
      PROJECT_CODE, 
      ACCOUNT_CODE, 
      PERIOD_YEAR, 
      PERIOD_MONTH, 
      FORECAST_TYPE,
      FORECAST_AMOUNT,
      ASSET_SUB_TYPE ,
      ASSET_LIFESPAN_Y
  ) VALUES (     
   i_data_record.FILE_ID         ,
   i_data_record.DEPARTMENT_CODE ,
   i_data_record.PROJECT_CODE    ,
   i_data_record.ACCOUNT_CODE    ,
   i_data_record.PERIOD_YEAR     ,
   i_data_record.PERIOD_MONTH    ,
   i_data_record.FORECAST_TYPE   ,
   i_data_record.FORECAST_AMOUNT ,
   i_data_record.ASSET_SUB_TYPE  ,
   i_data_record.ASSET_LIFESPAN_Y
  );
END SP_INSERT_ASSET_DATA; 
----------------------------------------------------------------------------------------------------------
PROCEDURE SP_INSERT_CONTRACT_DATA (i_data_record BUDGET_SMARTREP_CONTRACTDETAIL%rowtype) 
IS
BEGIN
  INSERT INTO  BUDGET_SMARTREP_CONTRACTDETAIL(
      FILE_ID                     , 
      DEPARTMENT_CODE             , 
      PROJECT_CODE                , 
      ACCOUNT_CODE                , 
      PERIOD_YEAR                 , 
      PERIOD_MONTH                , 
      FORECAST_TYPE               ,
      FORECAST_BUDGET             ,
      FORECAST_AMOUNT             ,
      CONTRACT_TYPE               ,
      CONTRACT_SUB_TYPE           ,
      CONTRACT_START_DATE         ,
      CONTRACT_END_DATE           ,
      CONTRACT_DURATION_Y         ,
      CONTRACT_TOTAL_VALUE  
  ) VALUES (     
   i_data_record.FILE_ID                ,
   i_data_record.DEPARTMENT_CODE        ,
   i_data_record.PROJECT_CODE           ,
   i_data_record.ACCOUNT_CODE           ,
   i_data_record.PERIOD_YEAR            ,
   i_data_record.PERIOD_MONTH           ,
   i_data_record.FORECAST_TYPE          ,
   i_data_record.FORECAST_BUDGET        ,
   i_data_record.FORECAST_AMOUNT        ,
   i_data_record.CONTRACT_TYPE          ,
   i_data_record.CONTRACT_SUB_TYPE      ,
   i_data_record.CONTRACT_START_DATE    ,
   i_data_record.CONTRACT_END_DATE      ,
   i_data_record.CONTRACT_DURATION_Y    ,
   i_data_record.CONTRACT_TOTAL_VALUE  
  );
END SP_INSERT_CONTRACT_DATA; 
----------------------------------------------------------------------------------------------------------
*/
----------------------------------------------------------------------------------------------------------
PROCEDURE SP_INSERT_FORECAST_DATA (i_data_record BUDGET_SMARTREP_FORECASTDETAIL%ROWTYPE)
IS
BEGIN
  MERGE INTO BUDGET_SMARTREP_FORECASTDETAIL t
  USING (
    SELECT
      i_data_record.FILE_ID           AS FILE_ID,
      i_data_record.DEPARTMENT_CODE   AS DEPARTMENT_CODE,
      i_data_record.PROJECT_CODE      AS PROJECT_CODE,
      i_data_record.PROJECT_NAME      AS PROJECT_NAME,
      i_data_record.ACCOUNT_CODE      AS ACCOUNT_CODE,
      i_data_record.PERIOD_YEAR       AS PERIOD_YEAR,
      i_data_record.PERIOD_MONTH      AS PERIOD_MONTH,
      i_data_record.FORECAST_TYPE     AS FORECAST_TYPE,
      i_data_record.FORECAST_BUDGET   AS FORECAST_BUDGET,
      i_data_record.FORECAST_AMOUNT   AS FORECAST_AMOUNT
    FROM dual
  ) s
  ON (
    t.DEPARTMENT_CODE = s.DEPARTMENT_CODE AND
    t.PROJECT_CODE    = TRIM(UPPER(s.PROJECT_CODE))    AND
    t.ACCOUNT_CODE    = s.ACCOUNT_CODE    AND
    t.PERIOD_YEAR     = s.PERIOD_YEAR     AND
    t.PERIOD_MONTH    = s.PERIOD_MONTH    AND
    t.FORECAST_TYPE   = s.FORECAST_TYPE
  )
  WHEN MATCHED THEN
    UPDATE SET
      t.FILE_ID         = s.FILE_ID,
      t.PROJECT_NAME    = s.PROJECT_NAME,
      t.FORECAST_BUDGET = s.FORECAST_BUDGET,
      t.FORECAST_AMOUNT = s.FORECAST_AMOUNT
  WHEN NOT MATCHED THEN
    INSERT (
      FILE_ID,
      DEPARTMENT_CODE,
      PROJECT_CODE,
      PROJECT_NAME,
      ACCOUNT_CODE,
      PERIOD_YEAR,
      PERIOD_MONTH,
      FORECAST_TYPE,
      FORECAST_BUDGET,
      FORECAST_AMOUNT
    )
    VALUES (
      s.FILE_ID,
      s.DEPARTMENT_CODE,
      s.PROJECT_CODE,
      s.PROJECT_NAME,
      s.ACCOUNT_CODE,
      s.PERIOD_YEAR,
      s.PERIOD_MONTH,
      s.FORECAST_TYPE,
      s.FORECAST_BUDGET,
      s.FORECAST_AMOUNT
    );
END SP_INSERT_FORECAST_DATA;
----------------------------------------------------------------------------------------------------------
PROCEDURE SP_INSERT_ASSET_DATA (i_data_record BUDGET_SMARTREP_ASSETDETAIL%ROWTYPE)
IS
BEGIN
  MERGE INTO BUDGET_SMARTREP_ASSETDETAIL t
  USING (
    SELECT
      i_data_record.FILE_ID           AS FILE_ID,
      i_data_record.DEPARTMENT_CODE   AS DEPARTMENT_CODE,
      i_data_record.PROJECT_CODE      AS PROJECT_CODE,
      i_data_record.ACCOUNT_CODE      AS ACCOUNT_CODE,
      i_data_record.PERIOD_YEAR       AS PERIOD_YEAR,
      i_data_record.PERIOD_MONTH      AS PERIOD_MONTH,
      i_data_record.FORECAST_TYPE     AS FORECAST_TYPE,
      i_data_record.FORECAST_AMOUNT   AS FORECAST_AMOUNT,
      i_data_record.ASSET_SUB_TYPE    AS ASSET_SUB_TYPE,
      i_data_record.ASSET_LIFESPAN_Y  AS ASSET_LIFESPAN_Y
    FROM dual
  ) s
  ON (
    t.DEPARTMENT_CODE = s.DEPARTMENT_CODE AND
    t.PROJECT_CODE    = s.PROJECT_CODE    AND
    t.ACCOUNT_CODE    = s.ACCOUNT_CODE    AND
    t.PERIOD_YEAR     = s.PERIOD_YEAR     AND
    t.PERIOD_MONTH    = s.PERIOD_MONTH    AND
    t.FORECAST_TYPE   = s.FORECAST_TYPE   AND
    t.ASSET_SUB_TYPE  = s.ASSET_SUB_TYPE
  )
  WHEN MATCHED THEN
    UPDATE SET
      t.FILE_ID           = s.FILE_ID,
      t.FORECAST_AMOUNT   = s.FORECAST_AMOUNT,
      t.ASSET_LIFESPAN_Y  = s.ASSET_LIFESPAN_Y
  WHEN NOT MATCHED THEN
    INSERT (
      FILE_ID,
      DEPARTMENT_CODE,
      PROJECT_CODE,
      ACCOUNT_CODE,
      PERIOD_YEAR,
      PERIOD_MONTH,
      FORECAST_TYPE,
      FORECAST_AMOUNT,
      ASSET_SUB_TYPE,
      ASSET_LIFESPAN_Y
    )
    VALUES (
      s.FILE_ID,
      s.DEPARTMENT_CODE,
      s.PROJECT_CODE,
      s.ACCOUNT_CODE,
      s.PERIOD_YEAR,
      s.PERIOD_MONTH,
      s.FORECAST_TYPE,
      s.FORECAST_AMOUNT,
      s.ASSET_SUB_TYPE,
      s.ASSET_LIFESPAN_Y
    );
END SP_INSERT_ASSET_DATA;
----------------------------------------------------------------------------------------------------------
PROCEDURE SP_INSERT_CONTRACT_DATA (i_data_record BUDGET_SMARTREP_CONTRACTDETAIL%ROWTYPE)
IS
BEGIN
  MERGE INTO BUDGET_SMARTREP_CONTRACTDETAIL t
  USING (
    SELECT
      i_data_record.FILE_ID              AS FILE_ID,
      i_data_record.DEPARTMENT_CODE      AS DEPARTMENT_CODE,
      i_data_record.PROJECT_CODE         AS PROJECT_CODE,
      i_data_record.ACCOUNT_CODE         AS ACCOUNT_CODE,
      i_data_record.PERIOD_YEAR          AS PERIOD_YEAR,
      i_data_record.PERIOD_MONTH         AS PERIOD_MONTH,
      i_data_record.FORECAST_TYPE        AS FORECAST_TYPE,
      i_data_record.FORECAST_BUDGET      AS FORECAST_BUDGET,
      i_data_record.FORECAST_AMOUNT      AS FORECAST_AMOUNT,
      i_data_record.CONTRACT_TYPE        AS CONTRACT_TYPE,
      i_data_record.CONTRACT_SUB_TYPE    AS CONTRACT_SUB_TYPE,
      i_data_record.CONTRACT_START_DATE  AS CONTRACT_START_DATE,
      i_data_record.CONTRACT_END_DATE    AS CONTRACT_END_DATE,
      i_data_record.CONTRACT_DURATION_Y  AS CONTRACT_DURATION_Y,
      i_data_record.CONTRACT_TOTAL_VALUE AS CONTRACT_TOTAL_VALUE
    FROM dual
  ) s
  ON (
    t.DEPARTMENT_CODE   = s.DEPARTMENT_CODE AND
    t.PROJECT_CODE      = s.PROJECT_CODE    AND
    t.ACCOUNT_CODE      = s.ACCOUNT_CODE    AND
    t.PERIOD_YEAR       = s.PERIOD_YEAR     AND
    t.PERIOD_MONTH      = s.PERIOD_MONTH    AND
    t.FORECAST_TYPE     = s.FORECAST_TYPE   AND
    t.CONTRACT_TYPE     = s.CONTRACT_TYPE   AND
    t.CONTRACT_SUB_TYPE = s.CONTRACT_SUB_TYPE
  )
  WHEN MATCHED THEN
    UPDATE SET
      t.FILE_ID              = s.FILE_ID,
      t.FORECAST_BUDGET      = s.FORECAST_BUDGET,
      t.FORECAST_AMOUNT      = s.FORECAST_AMOUNT,
      t.CONTRACT_START_DATE  = s.CONTRACT_START_DATE,
      t.CONTRACT_END_DATE    = s.CONTRACT_END_DATE,
      t.CONTRACT_DURATION_Y  = s.CONTRACT_DURATION_Y,
      t.CONTRACT_TOTAL_VALUE = s.CONTRACT_TOTAL_VALUE
  WHEN NOT MATCHED THEN
    INSERT (
      FILE_ID,
      DEPARTMENT_CODE,
      PROJECT_CODE,
      ACCOUNT_CODE,
      PERIOD_YEAR,
      PERIOD_MONTH,
      FORECAST_TYPE,
      FORECAST_BUDGET,
      FORECAST_AMOUNT,
      CONTRACT_TYPE,
      CONTRACT_SUB_TYPE,
      CONTRACT_START_DATE,
      CONTRACT_END_DATE,
      CONTRACT_DURATION_Y,
      CONTRACT_TOTAL_VALUE
    )
    VALUES (
      s.FILE_ID,
      s.DEPARTMENT_CODE,
      s.PROJECT_CODE,
      s.ACCOUNT_CODE,
      s.PERIOD_YEAR,
      s.PERIOD_MONTH,
      s.FORECAST_TYPE,
      s.FORECAST_BUDGET,
      s.FORECAST_AMOUNT,
      s.CONTRACT_TYPE,
      s.CONTRACT_SUB_TYPE,
      s.CONTRACT_START_DATE,
      s.CONTRACT_END_DATE,
      s.CONTRACT_DURATION_Y,
      s.CONTRACT_TOTAL_VALUE
    );
END SP_INSERT_CONTRACT_DATA;
----------------------------------------------------------------------------------------------------------
procedure UPDATE_FLAG_SMARTREP_STG(p_type IN VARCHAR2) is
BEGIN

       UPDATE BUDGET_SMARTREP_STG SET 
       CURRENT_FLAG = 0    
       WHERE CURRENT_FLAG = 1 AND UPPER(TYPE_CODE) = UPPER(p_type) ;                      
               
END UPDATE_FLAG_SMARTREP_STG;

----------------------------------------------------------------------------------------------------------

procedure EXEC_SP_BUDGET_SMARTREP (p_type IN VARCHAR2)
  is
BEGIN
    begin
      
        SP_BUDGET_SMARTREP_MAPPING(p_type);   
                                           
        COMMIT;
    EXCEPTION
        WHEN OTHERS THEN
            ROLLBACK;
            DBMS_OUTPUT.PUT_LINE('An error occurred: ' || SQLERRM);
    END;   
    
 END EXEC_SP_BUDGET_SMARTREP;


---------------------------------------------------------------------------------------------------------------------
PROCEDURE UPSERT_MASTER_KEY (p_type IN VARCHAR2) IS
 rows_processed INTEGER := 0;
 v_file_id INTEGER;
BEGIN

    BEGIN
        IF UPPER(p_type) = 'KEY' THEN
            -- Process distinct data from BUDGET_SMARTREP_PRODEPT_TMP for BUDGET_SMARTREP_PROJECT
            MERGE INTO BUDGET_SMARTREP_PROJECT main
            USING (
                SELECT DISTINCT department_code, budget_type, project_code, project_name, file_id
                FROM BUDGET_SMARTREP_PRODEPT_TMP
            ) temp
            ON (
                main.PROJECT_CODE = temp.PROJECT_CODE 
                AND main.DEPARTMENT_CODE = temp.DEPARTMENT_CODE              
            )
            WHEN MATCHED THEN
                UPDATE SET 
                    main.PROJECT_NAME = temp.PROJECT_NAME,
                    main.BUDGET_TYPE = temp.BUDGET_TYPE,
                    main.FILE_ID = temp.FILE_ID
                WHERE main.PROJECT_NAME <> temp.PROJECT_NAME OR main.BUDGET_TYPE <> temp.BUDGET_TYPE
            WHEN NOT MATCHED THEN
                INSERT (department_code, budget_type, project_code, project_name, file_id)
                VALUES (temp.department_code, temp.budget_type, temp.project_code, temp.project_name, temp.file_id);

            -- Check the number of rows affected by the MERGE
            rows_processed := rows_processed + SQL%ROWCOUNT;
            
            -- Delete Operation: Remove records from main table that do not exist in the temp table
            DELETE FROM BUDGET_SMARTREP_PROJECT main
            WHERE NOT EXISTS (
                SELECT 1
                FROM BUDGET_SMARTREP_PRODEPT_TMP temp
                WHERE main.PROJECT_CODE = temp.PROJECT_CODE 
                AND main.DEPARTMENT_CODE = temp.DEPARTMENT_CODE 
            );
            
            -- Check the number of rows affected by the DELETE
            rows_processed := rows_processed + SQL%ROWCOUNT;

            -- Process distinct data from BUDGET_SMARTREP_PRODEPT_TMP for BUDGET_SMARTREP_DEPARTMENT
            MERGE INTO BUDGET_SMARTREP_DEPARTMENT main
            USING (
                SELECT DISTINCT department_code, department_name, file_id
                FROM BUDGET_SMARTREP_PRODEPT_TMP
            ) temp
            ON (
                main.DEPARTMENT_CODE = temp.DEPARTMENT_CODE                
            )
            WHEN MATCHED THEN
                UPDATE SET 
                    main.DEPARTMENT_NAME = temp.DEPARTMENT_NAME,
                    main.FILE_ID = temp.FILE_ID
                WHERE main.DEPARTMENT_NAME <> temp.DEPARTMENT_NAME
            WHEN NOT MATCHED THEN
                INSERT (department_code, department_name, file_id)
                VALUES (temp.department_code, temp.department_name, temp.file_id);

            -- Check the number of rows affected by the MERGE
            rows_processed := rows_processed + SQL%ROWCOUNT;

            -- Delete Operation: Remove records from main table that do not exist in the temp table
            DELETE FROM BUDGET_SMARTREP_DEPARTMENT main
            WHERE NOT EXISTS (
                SELECT 1
                FROM BUDGET_SMARTREP_PRODEPT_TMP temp
                WHERE main.DEPARTMENT_CODE = temp.DEPARTMENT_CODE   
            );
            -- Check the number of rows affected by the DELETE
            rows_processed := rows_processed + SQL%ROWCOUNT;

            -- If no rows were processed, delete from BUDGET_SMARTREP_FILE_INFO
            IF rows_processed = 0 THEN
                SELECT DISTINCT FILE_ID INTO v_file_id
                FROM BUDGET_SMARTREP_PRODEPT_TMP;

                DELETE FROM BUDGET_SMARTREP_FILE_INFO 
                WHERE FILE_ID = v_file_id AND TYPE_CODE = UPPER(p_type);
            END IF;  

            -- Check the number of rows affected by the DELETE
            rows_processed := rows_processed + SQL%ROWCOUNT;

            -- Delete processed data from BUDGET_SMARTREP_PRODEPT_TMP
            DELETE FROM BUDGET_SMARTREP_PRODEPT_TMP;
            COMMIT;

        ELSIF UPPER(p_type) = 'ACCOUNT' THEN
            -- Merge Operation: Update existing records and insert new records
            MERGE INTO BUDGET_SMARTREP_ACCOUNT main
            USING (
                SELECT DISTINCT group_type, account_code, account_name, mis_rep_als_code, account_index, file_id
                FROM BUDGET_SMARTREP_ACCOUNT_TMP
            ) temp
            ON (main.ACCOUNT_CODE = temp.ACCOUNT_CODE)
            WHEN MATCHED THEN
                UPDATE SET 
                    main.GROUP_TYPE = temp.GROUP_TYPE,
                    main.ACCOUNT_NAME = temp.ACCOUNT_NAME,       
                    main.MIS_REP_ALS_CODE = temp.MIS_REP_ALS_CODE,  
                    main.ACCOUNT_INDEX = temp.ACCOUNT_INDEX,
                    main.FILE_ID = temp.FILE_ID
                WHERE
                    main.GROUP_TYPE <> temp.GROUP_TYPE OR
                    main.ACCOUNT_NAME <> temp.ACCOUNT_NAME OR      
                    main.MIS_REP_ALS_CODE <> temp.MIS_REP_ALS_CODE OR
                    main.ACCOUNT_INDEX <> temp.ACCOUNT_INDEX
            WHEN NOT MATCHED THEN
                INSERT (group_type, account_code, account_name, mis_rep_als_code, account_index, file_id)
                VALUES (temp.group_type, temp.account_code, temp.account_name, temp.mis_rep_als_code, temp.account_index, temp.file_id);

            -- Check the number of rows affected by the MERGE
            rows_processed := rows_processed + SQL%ROWCOUNT;

            -- Delete Operation: Remove records from main table that do not exist in the temp table
            DELETE FROM BUDGET_SMARTREP_ACCOUNT main
            WHERE NOT EXISTS (
                SELECT 1
                FROM BUDGET_SMARTREP_ACCOUNT_TMP temp
                WHERE main.ACCOUNT_CODE = temp.ACCOUNT_CODE
            );
            -- Check the number of rows affected by the DELETE
            rows_processed := rows_processed + SQL%ROWCOUNT;

            -- If no rows were processed, delete from BUDGET_SMARTREP_FILE_INFO
            IF rows_processed = 0 THEN
                SELECT DISTINCT FILE_ID INTO v_file_id
                FROM BUDGET_SMARTREP_ACCOUNT_TMP;

                DELETE FROM BUDGET_SMARTREP_FILE_INFO 
                WHERE FILE_ID = v_file_id AND TYPE_CODE = UPPER(p_type);
            END IF;  

            -- Delete processed data from BUDGET_SMARTREP_ACCOUNT_TMP
            DELETE FROM BUDGET_SMARTREP_ACCOUNT_TMP;

            -- Commit the transaction
            COMMIT;
        END IF;


    EXCEPTION
        WHEN OTHERS THEN
            ROLLBACK;
            RAISE;
    END;
END UPSERT_MASTER_KEY;

---------------------------------------------------------------------------------------------------------------------
procedure SP_INSERT_FILE_INFO_LOG(
  p_USER_ID IN VARCHAR2
  ,p_FILE_SEQ IN NUMBER
  ) is
  v_FILE_SEQ NUMBER;
BEGIN
    BEGIN
     SELECT MAX(FILE_SEQ) + 1 INTO v_FILE_SEQ FROM BUDGET_SMARTREP_FILE_INFO_LOG;
     
     IF v_FILE_SEQ IS NULL THEN
        v_FILE_SEQ := 1; 
     END IF;

      INSERT INTO BUDGET_SMARTREP_FILE_INFO_LOG   (
      FILE_SEQ
      ,USER_ID
      ,FILE_ID
      ,FILE_NAME
      ,TYPE_CODE
      ,COUNT_DATA
      ,SUM_AMOUNT
      ,FILE_CREATE_DATE
      ,FILE_UPDATE_DATE
      ,EFFECTIVE_DATE
      ,CURRENT_FLAG 
      )
      SELECT v_FILE_SEQ ,p_USER_ID,FILE_ID ,FILE_NAME,TYPE_CODE,COUNT_DATA,SUM_AMOUNT, FILE_CREATE_DATE,FILE_UPDATE_DATE,SYSDATE,1
      FROM BUDGET_SMARTREP_FILE_INFO
      WHERE FILE_SEQ = p_FILE_SEQ ;
      
      SP_BUDGET_REMOVE_FILE_ID(p_FILE_SEQ);
      
    COMMIT;
    EXCEPTION
        WHEN OTHERS THEN
            ROLLBACK;
            RAISE;
    END;
      
END SP_INSERT_FILE_INFO_LOG;
---------------------------------------------------------------------------------------------------------------------
PROCEDURE SP_BUDGET_REMOVE_FILE_ID(p_FILE_SEQ IN NUMBER) is
  v_TYPE_CODE varchar2(50);
  v_FILE_ID number;
BEGIN
      SELECT TYPE_CODE, FILE_ID
      INTO v_TYPE_CODE, v_FILE_ID
      FROM BUDGET_SMARTREP_FILE_INFO
      WHERE FILE_SEQ = p_FILE_SEQ;
      
      IF    (UPPER(v_TYPE_CODE) = 'KEY')      THEN    
            DELETE FROM BUDGET_SMARTREP_PROJECT WHERE FILE_ID = v_FILE_ID;
            DELETE FROM BUDGET_SMARTREP_DEPARTMENT WHERE FILE_ID = v_FILE_ID;

      ELSIF (UPPER(v_TYPE_CODE) = 'ACCOUNT')  THEN
            DELETE FROM BUDGET_SMARTREP_ACCOUNT WHERE FILE_ID = v_FILE_ID;
            
      ELSIF (UPPER(v_TYPE_CODE) = 'BUDGET')   THEN
            DELETE FROM BUDGET_SMARTREP_BUDGETDETAIL WHERE FILE_ID = v_FILE_ID;      
            DELETE FROM BUDGET_SMARTREP_STG WHERE FILE_ID = v_FILE_ID and UPPER(TYPE_CODE) = UPPER(v_TYPE_CODE); 
              
      ELSIF (UPPER(v_TYPE_CODE) = 'ACTUAL')   THEN  
            DELETE FROM BUDGET_SMARTREP_ACTUALDETAIL WHERE FILE_ID = v_FILE_ID;
            DELETE FROM BUDGET_SMARTREP_STG WHERE FILE_ID = v_FILE_ID and UPPER(TYPE_CODE) = UPPER(v_TYPE_CODE);  

      ELSIF (UPPER(v_TYPE_CODE) = 'ADJUST')   THEN
            DELETE FROM BUDGET_SMARTREP_ADJUSTDETAIL WHERE FILE_ID = v_FILE_ID;      
            DELETE FROM BUDGET_SMARTREP_STG WHERE FILE_ID = v_FILE_ID and UPPER(TYPE_CODE) = UPPER(v_TYPE_CODE); 
            
      ELSIF (UPPER(v_TYPE_CODE) = 'FORECAST')   THEN
            DELETE FROM BUDGET_SMARTREP_FORECASTDETAIL WHERE FILE_ID = v_FILE_ID;    
            DELETE FROM BUDGET_SMARTREP_ASSETDETAIL    WHERE FILE_ID = v_FILE_ID;      
            DELETE FROM BUDGET_SMARTREP_CONTRACTDETAIL WHERE FILE_ID = v_FILE_ID;        

      END IF;
            DELETE FROM BUDGET_SMARTREP_FILE_INFO WHERE FILE_SEQ = p_FILE_SEQ;
            
END SP_BUDGET_REMOVE_FILE_ID;
---------------------------------------------------------------------------------------------------------------------
PROCEDURE sp_search_budget_data (
  p_file_id    IN BUDGET_SMARTREP_FILE_INFO.FILE_ID%TYPE,
  p_type_code  IN BUDGET_SMARTREP_FILE_INFO.TYPE_CODE%TYPE,
  p_asof_start IN BUDGET_SMARTREP_FILE_INFO.EFFECTIVE_DATE%TYPE,
  p_asof_end   IN BUDGET_SMARTREP_FILE_INFO.EFFECTIVE_DATE%TYPE,
  p_result     OUT SYS_REFCURSOR
)
AS
  v_sql VARCHAR2(4000);
BEGIN
  v_sql := 'SELECT DISTINCT f.FILE_SEQ,f.FILE_ID, f.FILE_NAME,f.COUNT_DATA,f.SUM_AMOUNT, TO_CHAR(f.EFFECTIVE_DATE, ''DD/MM/YYYY'') EFFECTIVE_DATE ';

  IF p_type_code = 'BUDGET' THEN
    v_sql := v_sql || 'FROM BUDGET_SMARTREP_FILE_INFO f ';
    v_sql := v_sql || 'LEFT JOIN BUDGET_SMARTREP_BUDGETDETAIL bd ON bd.file_id = f.file_id AND f.Type_Code = ''BUDGET'' ';
    v_sql := v_sql || 'WHERE f.Type_Code = ''BUDGET'' ';
 
  ELSIF p_type_code = 'ACTUAL' THEN
    v_sql := v_sql || 'FROM BUDGET_SMARTREP_FILE_INFO f ';
    v_sql := v_sql || 'LEFT JOIN BUDGET_SMARTREP_ACTUALDETAIL ad ON ad.file_id = f.file_id AND f.Type_Code = ''ACTUAL'' ';
    v_sql := v_sql || 'WHERE f.Type_Code = ''ACTUAL'' ';
    
  ELSIF p_type_code = 'ADJUST' THEN
    v_sql := v_sql || 'FROM BUDGET_SMARTREP_FILE_INFO f ';
    v_sql := v_sql || 'LEFT JOIN BUDGET_SMARTREP_ADJUSTDETAIL ajd ON ajd.file_id = f.file_id AND f.Type_Code = ''ADJUST'' ';
    v_sql := v_sql || 'WHERE f.Type_Code = ''ADJUST'' '; 
    
  ELSIF p_type_code = 'FORECAST' THEN
    v_sql := v_sql || 'FROM BUDGET_SMARTREP_FILE_INFO f ';
    v_sql := v_sql || 'LEFT JOIN BUDGET_SMARTREP_FORECASTDETAIL ajd ON ajd.file_id = f.file_id ';
    v_sql := v_sql || 'WHERE f.Type_Code = ''FORECAST'' ';       
  
  ELSE
    v_sql := v_sql || 'FROM BUDGET_SMARTREP_FILE_INFO f ';
    v_sql := v_sql || 'LEFT JOIN BUDGET_SMARTREP_ADJUSTDETAIL ajd ON ajd.file_id = f.file_id AND f.Type_Code = ''ADJUST'' ';
    v_sql := v_sql || 'LEFT JOIN BUDGET_SMARTREP_ACTUALDETAIL ad ON ad.file_id = f.file_id AND f.Type_Code = ''ACTUAL'' ';
    v_sql := v_sql || 'LEFT JOIN BUDGET_SMARTREP_BUDGETDETAIL bd ON bd.file_id = f.file_id AND f.Type_Code = ''BUDGET'' ';
    v_sql := v_sql || 'WHERE f.Type_Code IN (''ACTUAL'', ''BUDGET'',''ADJUST'') ';
  END IF;

  -- Add the FILE_ID condition only if p_file_id is not null
  IF p_file_id IS NOT NULL THEN
    v_sql := v_sql || 'AND f.FILE_ID = :p_file_id ';
  END IF;

  IF p_asof_start IS NOT NULL AND p_asof_end IS NOT NULL THEN
    v_sql := v_sql || 'AND TRUNC(f.EFFECTIVE_DATE) BETWEEN :asof_start AND :asof_end ';
  ELSIF p_asof_start IS NOT NULL THEN
    v_sql := v_sql || 'AND TRUNC(f.EFFECTIVE_DATE) >= :asof_start ';
  ELSIF p_asof_end IS NOT NULL THEN
    v_sql := v_sql || 'AND TRUNC(f.EFFECTIVE_DATE) <= :asof_end ';
  END IF;

  -- Open the cursor conditionally based on the presence of asof_start, asof_end, and p_file_id
  IF p_asof_start IS NOT NULL AND p_asof_end IS NOT NULL THEN
    IF p_file_id IS NOT NULL THEN
      OPEN p_result FOR v_sql USING p_file_id, p_asof_start, p_asof_end;
    ELSE
      OPEN p_result FOR v_sql USING p_asof_start, p_asof_end;
    END IF;
  ELSIF p_asof_start IS NOT NULL THEN
    IF p_file_id IS NOT NULL THEN
      OPEN p_result FOR v_sql USING p_file_id, p_asof_start;
    ELSE
      OPEN p_result FOR v_sql USING p_asof_start;
    END IF;
  ELSIF p_asof_end IS NOT NULL THEN
    IF p_file_id IS NOT NULL THEN
      OPEN p_result FOR v_sql USING p_file_id, p_asof_end;
    ELSE
      OPEN p_result FOR v_sql USING p_asof_end;
    END IF;
  ELSE
    IF p_file_id IS NOT NULL THEN
      OPEN p_result FOR v_sql USING p_file_id;
    ELSE
      OPEN p_result FOR v_sql;
    END IF;
  END IF;

END sp_search_budget_data;
---------------------------------------------------------------------------------------------------------------------
PROCEDURE BAU_ASSET_SUMMARY(
  p_result OUT SYS_REFCURSOR
)
IS
BEGIN
       OPEN p_result for
  
          WITH FORECAST_BASE AS (
            SELECT DISTINCT TO_NUMBER(PERIOD_YEAR) AS BASE_YEAR
            FROM BUDGET_SMARTREP_FORECASTDETAIL
            WHERE FORECAST_TYPE = 0 AND PROJECT_CODE = 'BAU'
          ),
          FORECAST_RANKED AS (
            SELECT 
              T.ACCOUNT_CODE,
              T.DEPARTMENT_CODE,
              T.PROJECT_CODE,
              T.PROJECT_NAME,
              T.FORECAST_TYPE,
              TO_NUMBER(T.PERIOD_YEAR) AS PERIOD_YEAR,
              T.PERIOD_MONTH,
              T.FORECAST_AMOUNT,
              B.BASE_YEAR,
              B.BASE_YEAR + T.FORECAST_TYPE AS SORT_YEAR
            FROM BUDGET_SMARTREP_FORECASTDETAIL T
            JOIN FORECAST_BASE B ON TO_NUMBER(T.PERIOD_YEAR) = B.BASE_YEAR + T.FORECAST_TYPE
            WHERE T.FORECAST_TYPE BETWEEN 0 AND 3
              AND T.PROJECT_CODE = 'BAU'
          )

          SELECT 
            F.ACCOUNT_CODE,
            F.PROJECT_CODE,
            F.PROJECT_NAME,
            F.DEPARTMENT_CODE,
            'Y' || F.FORECAST_TYPE || ' : ' || TO_CHAR(F.PERIOD_YEAR) AS PERIOD_YEAR,
            F.PERIOD_MONTH
          FROM FORECAST_RANKED F
          ORDER BY F.BASE_YEAR DESC, F.FORECAST_TYPE ASC, F.ACCOUNT_CODE ;

END BAU_ASSET_SUMMARY;
---------------------------------------------------------------------------------------------------------------------
PROCEDURE PROJECT_ASSET_SUMMARY(
  p_result OUT SYS_REFCURSOR
)
IS 
BEGIN
  OPEN p_result for
  
          WITH FORECAST_BASE AS (
            SELECT DISTINCT TO_NUMBER(PERIOD_YEAR) AS BASE_YEAR
            FROM BUDGET_SMARTREP_FORECASTDETAIL
            WHERE FORECAST_TYPE = 0 AND PROJECT_CODE <> 'BAU'
          ),
          FORECAST_RANKED AS (
            SELECT 
              T.ACCOUNT_CODE,
              T.DEPARTMENT_CODE,
              T.PROJECT_CODE,
              T.PROJECT_NAME,
              T.FORECAST_TYPE,
              TO_NUMBER(T.PERIOD_YEAR) AS PERIOD_YEAR,
              T.PERIOD_MONTH,
              T.FORECAST_AMOUNT,
              B.BASE_YEAR,
              B.BASE_YEAR + T.FORECAST_TYPE AS SORT_YEAR
            FROM BUDGET_SMARTREP_FORECASTDETAIL T
            JOIN FORECAST_BASE B ON TO_NUMBER(T.PERIOD_YEAR) = B.BASE_YEAR + T.FORECAST_TYPE
            WHERE T.FORECAST_TYPE BETWEEN 0 AND 3
              AND T.PROJECT_CODE <> 'BAU'
          )

          SELECT 
            F.ACCOUNT_CODE,
            F.PROJECT_CODE,
            F.PROJECT_NAME,
            F.DEPARTMENT_CODE,
            'Y' || F.FORECAST_TYPE || ' : ' || TO_CHAR(F.PERIOD_YEAR) AS PERIOD_YEAR,
            F.PERIOD_MONTH
          FROM FORECAST_RANKED F
          ORDER BY F.BASE_YEAR DESC, F.FORECAST_TYPE ASC, F.ACCOUNT_CODE ;

END PROJECT_ASSET_SUMMARY;
---------------------------------------------------------------------------------------------------------------------
PROCEDURE GET_ASSET_DATA(
  p_result OUT SYS_REFCURSOR
)
IS
BEGIN
  OPEN p_result FOR
  WITH FORECAST_BASE AS (
            SELECT DISTINCT TO_NUMBER(PERIOD_YEAR) + 1 AS BASE_YEAR
            FROM BUDGET_SMARTREP_ASSETDETAIL
            WHERE FORECAST_TYPE = 0
          )

    select 

    DEPARTMENT_CODE ,
    PROJECT_CODE,
    ACCOUNT_CODE,
    PERIOD_YEAR,
    --PERIOD_MONTH,
    --FORECAST_TYPE,
    ROUND(SUM(t.FORECAST_AMOUNT), 0) FORECAST_AMOUNT,
    CASE WHEN ASSET_SUB_TYPE = '(ระบุ)' THEN 'ยังไม่ระบุ' ELSE ASSET_SUB_TYPE END AS ASSET_SUB_TYPE
    --ASSET_LIFESPAN_Y

    from BUDGET_SMARTREP_ASSETDETAIL t
    JOIN FORECAST_BASE B ON TO_NUMBER(T.PERIOD_YEAR) = B.BASE_YEAR 
    GROUP BY
    DEPARTMENT_CODE ,
    PROJECT_CODE,
    ACCOUNT_CODE,
    PERIOD_YEAR,
    --PERIOD_MONTH,
    --FORECAST_TYPE,
    --FORECAST_AMOUNT,
    ASSET_SUB_TYPE
    --ASSET_LIFESPAN_Y
    HAVING SUM(FORECAST_AMOUNT) > 0;
END GET_ASSET_DATA;
---------------------------------------------------------------------------------------------------------------------
PROCEDURE GET_CONTRACT_DATA(
  p_result OUT SYS_REFCURSOR
)
IS
BEGIN
  OPEN p_result FOR
 
  WITH CONTRACT_BASE AS (
     SELECT DISTINCT TO_NUMBER(PERIOD_YEAR) AS BASE_YEAR
     FROM BUDGET_SMARTREP_CONTRACTDETAIL
     WHERE FORECAST_TYPE = 0 AND PROJECT_CODE = 'BAU'
   )
  select 

  t.DEPARTMENT_CODE      ,
  t.PROJECT_CODE         ,
  t.ACCOUNT_CODE         ,
  t.PERIOD_YEAR          ,
  t.PERIOD_MONTH         ,
  t.FORECAST_TYPE        ,
  t.FORECAST_BUDGET      ,
  t.FORECAST_AMOUNT      ,
  t.CONTRACT_TYPE        ,
  t.CONTRACT_SUB_TYPE    ,
  t.CONTRACT_START_DATE  ,
  t.CONTRACT_END_DATE    ,
  t.CONTRACT_DURATION_Y  ,
  t.CONTRACT_TOTAL_VALUE    

  FROM BUDGET_SMARTREP_CONTRACTDETAIL T
  JOIN CONTRACT_BASE B ON TO_NUMBER(T.PERIOD_YEAR) = B.BASE_YEAR + T.FORECAST_TYPE
  WHERE T.FORECAST_TYPE BETWEEN 0 AND 3
  AND FORECAST_AMOUNT <> 0;


END GET_CONTRACT_DATA;
---------------------------------------------------------------------------------------------------------------------

PROCEDURE GET_ACTUAL_DATA(
  p_budget_type IN VARCHAR2,
  p_result OUT SYS_REFCURSOR
)
IS
BEGIN
  OPEN p_result FOR

        SELECT DISTINCT
          CASE WHEN p_budget_type <> 'BAU' THEN 'Project' ELSE 'BAU' END AS BUDGET_TYPE,
          f.DEPARTMENT_CODE,
          d.new_department_name AS DEPARTMENT_NAME,
          f.PROJECT_CODE,
          p.project_name,
          TO_CHAR(TO_DATE(f.PERIOD_MONTH || '/' || f.PERIOD_YEAR, 'MM/YYYY'), 'Mon-', 'NLS_DATE_LANGUAGE=American') 
            || SUBSTR(TO_CHAR(f.PERIOD_YEAR ), -2) AS MMMYYYY,
          TO_CHAR(TO_DATE(f.PERIOD_MONTH || '/' || f.PERIOD_YEAR, 'MM/YYYY'), 'DD/MM/') 
            || TO_CHAR(f.PERIOD_YEAR ) || ' 00:00' AS ACCOUNTING_PERIOD,
          a.mis_rep_als_code,
          f.ACCOUNT_CODE,
          a.account_name,
          f.FORECAST_AMOUNT AS SUM_OF_BASE_AMOUNT,
          f.PERIOD_YEAR,
          f.PERIOD_MONTH

    FROM BUDGET_SMARTREP_FORECASTDETAIL f
    LEFT JOIN BUDGET_DEPARTMENT_MAPPING d on d.new_department_code = f.department_code
    LEFT JOIN budget_smartrep_account a on a.account_code = f.account_code 
    LEFT JOIN budget_smartrep_project p on p.project_code = f.project_code  and d.old_department_code = p.department_code

        WHERE ( (UPPER(p_budget_type) = 'BAU'  AND f.PROJECT_CODE = 'BAU')
         OR (UPPER(p_budget_type) <> 'BAU' AND f.PROJECT_CODE <> 'BAU') )
         /*AND TO_NUMBER(f.PERIOD_YEAR) = (
                  SELECT DISTINCT TO_NUMBER(PERIOD_YEAR) AS BASE_YEAR
                   FROM BUDGET_SMARTREP_FORECASTDETAIL
                   WHERE FORECAST_TYPE = 0 
         )*/
         AND TO_NUMBER(f.PERIOD_YEAR) = (
               SELECT MAX(TO_NUMBER(PERIOD_YEAR)) AS BASE_YEAR
                FROM BUDGET_SMARTREP_FORECASTDETAIL
                WHERE FORECAST_TYPE = 0 
        )
         
    ORDER BY DEPARTMENT_CODE, ACCOUNTING_PERIOD, ACCOUNT_CODE;
END GET_ACTUAL_DATA;

---------------------------------------------------------------------------------------------------------------------
PROCEDURE GET_BUDGET_DATA(
  p_budget_type IN VARCHAR2,
  p_result OUT SYS_REFCURSOR
)
IS 
BEGIN
  OPEN p_result for
    -- สมมติให้ส่งค่าพารามิเตอร์เป็น UPPERCASE มาเลย เช่น p_budget_type = 'BAU' / 'PROJECT'
    WITH fb AS (  -- แทน FORECAST_BASE เดิม ให้เหลือเท่าที่ต้องใช้ และทำให้ง่ายต่อ join
      SELECT /*+ MATERIALIZE */ TO_NUMBER(period_year) AS period_year
      FROM BUDGET_SMARTREP_FORECASTDETAIL
      WHERE forecast_type = 0
      GROUP BY TO_NUMBER(period_year)
    )
    SELECT 
        CASE WHEN p_budget_type <> 'BAU' THEN F.PROJECT_CODE || F.DEPARTMENT_CODE ELSE '' END AS "KEY",
        F.DEPARTMENT_CODE,
        M.NEW_DEPARTMENT_NAME AS DEPARTMENT_NAME,
        CASE WHEN p_budget_type <> 'BAU' THEN 'Project' ELSE 'BAU' END AS BUDGET_TYPE,
        F.PROJECT_CODE,
        F.PROJECT_NAME,
        A.GROUP_TYPE,
        A.MIS_REP_ALS_CODE,
        A.ACCOUNT_CODE,
        A.ACCOUNT_NAME,

        CASE 
          WHEN F.PERIOD_MONTH = 1 AND fb.period_year IS NOT NULL THEN F.FORECAST_BUDGET 
          WHEN fb.period_year IS NULL                      THEN F.FORECAST_AMOUNT 
          ELSE 0 
        END AS BASE_AMOUNT,

        -- ใช้ DATE สำหรับคำนวณ/จัดเรียง แล้วค่อย format เป็นข้อความตอนแสดง
        TO_CHAR(TO_DATE(F.PERIOD_YEAR || LPAD(F.PERIOD_MONTH,2,'0'), 'YYYYMM'), 'DD/MM/YYYY') AS ACCOUNTING_PERIOD,

        F.PERIOD_YEAR,
        F.PERIOD_MONTH
    FROM BUDGET_SMARTREP_FORECASTDETAIL F
    JOIN BUDGET_DEPARTMENT_MAPPING M 
      ON M.NEW_DEPARTMENT_CODE = F.DEPARTMENT_CODE
    JOIN BUDGET_SMARTREP_ACCOUNT A 
      ON A.ACCOUNT_CODE = F.ACCOUNT_CODE
    LEFT JOIN fb 
      ON fb.period_year = TO_NUMBER(F.PERIOD_YEAR)
    WHERE
          ( p_budget_type = 'BAU'  AND F.PROJECT_CODE = 'BAU')
       OR ( p_budget_type <> 'BAU' AND F.PROJECT_CODE <> 'BAU')
    ORDER BY 
        F.DEPARTMENT_CODE,
        TO_DATE(F.PERIOD_YEAR || LPAD(F.PERIOD_MONTH,2,'0'), 'YYYYMM'),
        F.PROJECT_CODE ASC,
        A.GROUP_TYPE DESC,
        A.ACCOUNT_CODE ASC;
END GET_BUDGET_DATA;
---------------------------------------------------------------------------------------------------------------------

PROCEDURE GET_ALL_DEPT(
  p_result OUT SYS_REFCURSOR
)
IS 
BEGIN
  OPEN p_result for
  select DISTINCT
  NEW_DEPARTMENT_CODE AS DEPARTMENT_CODE,
  NEW_DEPARTMENT_NAME AS DEPARTMENT_NAME
  from BUDGET_DEPARTMENT_MAPPING t
  WHERE TO_NUMBER(T.YEAR) =
  (
      SELECT TO_NUMBER(MAX(PERIOD_YEAR)) AS BASE_YEAR
      FROM BUDGET_SMARTREP_FORECASTDETAIL
      WHERE FORECAST_TYPE = 0
  )
  --WHERE T.FORECAST_TYPE BETWEEN 0 AND 3
  ;
END GET_ALL_DEPT;
---------------------------------------------------------------------------------------------------------------------
PROCEDURE GET_ALL_ACC(
  p_result OUT SYS_REFCURSOR
)
IS 
BEGIN
  OPEN p_result for
  SELECT * 
  FROM BUDGET_SMARTREP_ACCOUNT
  ;
END GET_ALL_ACC;
---------------------------------------------------------------------------------------------------------------------
PROCEDURE GET_ALL_PROJECT(
  p_result OUT SYS_REFCURSOR
)
IS 
BEGIN
  OPEN p_result for
  SELECT 
     M.NEW_DEPARTMENT_CODE AS DEPARTMENT_CODE,
     P.PROJECT_CODE,
     P.PROJECT_NAME
  FROM BUDGET_SMARTREP_FORECASTDETAIL P
  JOIN BUDGET_DEPARTMENT_MAPPING M ON M.NEW_DEPARTMENT_CODE = P.DEPARTMENT_CODE
  
  ;
END GET_ALL_PROJECT;
---------------------------------------------------------------------------------------------------------------------

-- ============================================================
-- Web App procedures (added 2026-05-08)
-- ============================================================

PROCEDURE GET_DEPARTMENT_LIST_WEBAPP(
    p_result OUT SYS_REFCURSOR
) IS
BEGIN
    OPEN p_result FOR
        SELECT MAP_ID,
               DEPARTMENT_NAME,
               IS_ACTIVE,
               CURRENT_DEPT_CODES,
               DEPT_CODE_COUNT
        FROM   VW_BUDGET_SR_DEPARTMENT_LIST
        ORDER BY DEPARTMENT_NAME;
END GET_DEPARTMENT_LIST_WEBAPP;

---------------------------------------------------------------------------------------------------------------------

PROCEDURE GET_PROJECT_LIST_WEBAPP(
    p_map_id      IN  NUMBER,
    p_budget_type IN  VARCHAR2,
    p_result      OUT SYS_REFCURSOR
) IS
BEGIN
    OPEN p_result FOR
        SELECT MAP_ID,
               BUDGET_TYPE,
               PROJECT_CODE,
               PROJECT_NAME
        FROM   VW_BUDGET_SR_PROJECT_LIST
        WHERE  MAP_ID      = p_map_id
        AND    BUDGET_TYPE = p_budget_type
        ORDER BY PROJECT_CODE;
END GET_PROJECT_LIST_WEBAPP;

---------------------------------------------------------------------------------------------------------------------

PROCEDURE GET_PROJECT_BY_YEAR_WEBAPP(
    p_map_id      IN  NUMBER,
    p_budget_type IN  VARCHAR2,
    p_period_year IN  NUMBER,
    p_result      OUT SYS_REFCURSOR
) IS
BEGIN
    OPEN p_result FOR
        SELECT DISTINCT
               BUDGET_TYPE,
               PROJECT_CODE,
               PROJECT_NAME
        FROM   VW_BUDGET_SR_PROJECT_BY_YEAR
        WHERE  MAP_ID      = p_map_id
        AND    BUDGET_TYPE = p_budget_type
        AND    PERIOD_YEAR = p_period_year
        ORDER BY PROJECT_CODE;
END GET_PROJECT_BY_YEAR_WEBAPP;
---------------------------------------------------------------------------------------------------------------------
/*
PROCEDURE GET_BUDGET_DETAIL_WEBAPP(
    p_map_id       IN  NUMBER,
    p_project_code IN  VARCHAR2,
    p_period_year  IN  NUMBER,
    p_main_result  OUT SYS_REFCURSOR,
    p_brain_result OUT SYS_REFCURSOR,
    p_asset_result OUT SYS_REFCURSOR
) IS
BEGIN

    -- ─── Main grid ──────────────────────────────────────────────
    -- All accounts × 12 months × 5 amount columns
    -- Budget/Actual = Y0 only; Forecast = Y0..Y3
    OPEN p_main_result FOR
        WITH dept_codes AS (
            -- Resolve MAP_ID → CURRENT active DEPT_CODEs (§5.1 Rule B)
            SELECT DEPT_CODE
            FROM   BUDGET_SMARTREP_DEPT_MAP_DTL
            WHERE  MAP_ID = p_map_id
            AND    CURRENT_FLAG = 1
            AND    SYSDATE BETWEEN EFFECTIVE_START_DATE 
                              AND EFFECTIVE_END_DATE
        ),
        months AS (
            SELECT LEVEL AS PERIOD_MONTH 
            FROM   dual 
            CONNECT BY LEVEL <= 12
        ),
        budget_y0 AS (
            SELECT ACCOUNT_CODE, PERIOD_MONTH, SUM(BUDGET_AMOUNT) AS AMT
            FROM   BUDGET_SMARTREP_BUDGETDETAIL
            WHERE  DEPARTMENT_CODE IN (SELECT DEPT_CODE FROM dept_codes)
            AND    PROJECT_CODE    = p_project_code
            AND    PERIOD_YEAR     = p_period_year
            GROUP BY ACCOUNT_CODE, PERIOD_MONTH
        ),
        actual_y0 AS (
            SELECT ACCOUNT_CODE, PERIOD_MONTH, SUM(ACTUAL_AMOUNT) AS AMT
            FROM   BUDGET_SMARTREP_ACTUALDETAIL
            WHERE  DEPARTMENT_CODE IN (SELECT DEPT_CODE FROM dept_codes)
            AND    PROJECT_CODE    = p_project_code
            AND    PERIOD_YEAR     = p_period_year
            GROUP BY ACCOUNT_CODE, PERIOD_MONTH
        ),
        forecast_all AS (
            SELECT ACCOUNT_CODE, PERIOD_MONTH, PERIOD_YEAR, FORECAST_TYPE,
                   SUM(FORECAST_AMOUNT) AS AMT
            FROM   BUDGET_SMARTREP_FORECASTDETAIL
            WHERE  DEPARTMENT_CODE IN (SELECT DEPT_CODE FROM dept_codes)
            AND    PROJECT_CODE    = p_project_code
            AND    PERIOD_YEAR     IN (p_period_year,
                                       p_period_year + 1,
                                       p_period_year + 2,
                                       p_period_year + 3)
            GROUP BY ACCOUNT_CODE, PERIOD_MONTH, PERIOD_YEAR, FORECAST_TYPE
        )
        SELECT
            a.GROUP_TYPE,
            a.ACCOUNT_CODE,
            a.ACCOUNT_NAME,
            a.MIS_REP_ALS_CODE,
            a.ACCOUNT_INDEX,
            m.PERIOD_MONTH,
            NVL(b.AMT, 0)    AS BUDGET_Y0,
            NVL(ac.AMT, 0)   AS ACTUAL_Y0,
            NVL(f0.AMT, 0)   AS FORECAST_Y0,
            NVL(f1.AMT, 0)   AS FORECAST_Y1,
            NVL(f2.AMT, 0)   AS FORECAST_Y2,
            NVL(f3.AMT, 0)   AS FORECAST_Y3
        FROM       BUDGET_SMARTREP_ACCOUNT a
        CROSS JOIN months m
        LEFT JOIN  budget_y0 b
               ON b.ACCOUNT_CODE = a.ACCOUNT_CODE 
              AND b.PERIOD_MONTH = m.PERIOD_MONTH
        LEFT JOIN  actual_y0 ac
               ON ac.ACCOUNT_CODE = a.ACCOUNT_CODE 
              AND ac.PERIOD_MONTH = m.PERIOD_MONTH
        LEFT JOIN  forecast_all f0
               ON f0.ACCOUNT_CODE = a.ACCOUNT_CODE 
              AND f0.PERIOD_MONTH = m.PERIOD_MONTH
              AND f0.PERIOD_YEAR  = p_period_year
              AND f0.FORECAST_TYPE = 0
        LEFT JOIN  forecast_all f1
               ON f1.ACCOUNT_CODE = a.ACCOUNT_CODE 
              AND f1.PERIOD_MONTH = m.PERIOD_MONTH
              AND f1.PERIOD_YEAR  = p_period_year + 1
              AND f1.FORECAST_TYPE = 1
        LEFT JOIN  forecast_all f2
               ON f2.ACCOUNT_CODE = a.ACCOUNT_CODE 
              AND f2.PERIOD_MONTH = m.PERIOD_MONTH
              AND f2.PERIOD_YEAR  = p_period_year + 2
              AND f2.FORECAST_TYPE = 2
        LEFT JOIN  forecast_all f3
               ON f3.ACCOUNT_CODE = a.ACCOUNT_CODE 
              AND f3.PERIOD_MONTH = m.PERIOD_MONTH
              AND f3.PERIOD_YEAR  = p_period_year + 3
              AND f3.FORECAST_TYPE = 3
        ORDER BY a.ACCOUNT_INDEX, a.ACCOUNT_CODE, m.PERIOD_MONTH;

    -- ─── Brain Panel ────────────────────────────────────────────
    -- ACCOUNT_CODE = '60207001' only
    -- Sub-rows: CONTRACT_TYPE (4 fixed) × CONTRACT_SUB_TYPE (free-text)
    --          × 12 months × forecast year (Y0..Y3 — type 0..3)
    OPEN p_brain_result FOR
        WITH dept_codes AS (
            SELECT DEPT_CODE
            FROM   BUDGET_SMARTREP_DEPT_MAP_DTL
            WHERE  MAP_ID = p_map_id
            AND    CURRENT_FLAG = 1
            AND    SYSDATE BETWEEN EFFECTIVE_START_DATE 
                              AND EFFECTIVE_END_DATE
        )
        SELECT
            ACCOUNT_CODE,
            CONTRACT_TYPE,
            CONTRACT_SUB_TYPE,
            PERIOD_YEAR,
            PERIOD_MONTH,
            FORECAST_TYPE,
            NVL(FORECAST_BUDGET, 0) AS FORECAST_BUDGET,
            NVL(FORECAST_AMOUNT, 0) AS FORECAST_AMOUNT,
            CONTRACT_START_DATE,
            CONTRACT_END_DATE,
            NVL(CONTRACT_DURATION_Y, 0)  AS CONTRACT_DURATION_Y,
            NVL(CONTRACT_TOTAL_VALUE, 0) AS CONTRACT_TOTAL_VALUE
        FROM   BUDGET_SMARTREP_CONTRACTDETAIL
        WHERE  DEPARTMENT_CODE IN (SELECT DEPT_CODE FROM dept_codes)
        AND    PROJECT_CODE    = p_project_code
        AND    ACCOUNT_CODE    = '60207001'
        AND    PERIOD_YEAR     IN (p_period_year,
                                   p_period_year + 1,
                                   p_period_year + 2,
                                   p_period_year + 3)
        ORDER BY CONTRACT_TYPE, CONTRACT_SUB_TYPE, PERIOD_YEAR, PERIOD_MONTH;

    -- ─── Asset Panel ────────────────────────────────────────────
    -- ACCOUNT_CODE in 6 asset accounts
    -- Sub-rows: ASSET_SUB_TYPE (free-text)
    --          × 12 months × forecast year (Y0..Y3 — type 0..3)
    OPEN p_asset_result FOR
        WITH dept_codes AS (
            SELECT DEPT_CODE
            FROM   BUDGET_SMARTREP_DEPT_MAP_DTL
            WHERE  MAP_ID = p_map_id
            AND    CURRENT_FLAG = 1
            AND    SYSDATE BETWEEN EFFECTIVE_START_DATE 
                              AND EFFECTIVE_END_DATE
        )
        SELECT
            ACCOUNT_CODE,
            ASSET_SUB_TYPE,
            PERIOD_YEAR,
            PERIOD_MONTH,
            FORECAST_TYPE,
            NVL(FORECAST_AMOUNT, 0)    AS FORECAST_AMOUNT,
            NVL(ASSET_LIFESPAN_Y, 0)   AS ASSET_LIFESPAN_Y
        FROM   BUDGET_SMARTREP_ASSETDETAIL
        WHERE  DEPARTMENT_CODE IN (SELECT DEPT_CODE FROM dept_codes)
        AND    PROJECT_CODE    = p_project_code
        AND    ACCOUNT_CODE    IN ('10604001','10605001','10606001',
                                    '10607001','10608001','10701001')
        AND    PERIOD_YEAR     IN (p_period_year,
                                   p_period_year + 1,
                                   p_period_year + 2,
                                   p_period_year + 3)
        ORDER BY ACCOUNT_CODE, ASSET_SUB_TYPE, PERIOD_YEAR, PERIOD_MONTH;

END GET_BUDGET_DETAIL_WEBAPP;
*/
PROCEDURE GET_BUDGET_DETAIL_WEBAPP(
    p_map_id       IN  NUMBER,
    p_project_code IN  VARCHAR2,
    p_period_year  IN  NUMBER,           -- = FY (ปีงบที่ขอ เช่น 2027); Y0/current = p_period_year-1
    p_main_result  OUT SYS_REFCURSOR,
    p_brain_result OUT SYS_REFCURSOR,
    p_asset_result OUT SYS_REFCURSOR
) IS
BEGIN

    -- ─── Main grid ──────────────────────────────────────────────
    OPEN p_main_result FOR
        WITH dept_codes AS (
            SELECT DEPT_CODE
            FROM   BUDGET_SMARTREP_DEPT_MAP_DTL
            WHERE  MAP_ID = p_map_id
            AND    CURRENT_FLAG = 1
            AND    SYSDATE BETWEEN EFFECTIVE_START_DATE AND EFFECTIVE_END_DATE
        ),
        months AS (
            SELECT LEVEL AS PERIOD_MONTH FROM dual CONNECT BY LEVEL <= 12
        ),
        budget_y0 AS (
            SELECT ACCOUNT_CODE, PERIOD_MONTH, SUM(BUDGET_AMOUNT) AS AMT
            FROM   BUDGET_SMARTREP_BUDGETDETAIL
            WHERE  DEPARTMENT_CODE IN (SELECT DEPT_CODE FROM dept_codes)
            AND    PROJECT_CODE    = p_project_code
            AND    PERIOD_YEAR     = p_period_year - 1          -- ★ CHANGED: was p_period_year
            GROUP BY ACCOUNT_CODE, PERIOD_MONTH
        ),
        actual_y0 AS (
            SELECT ACCOUNT_CODE, PERIOD_MONTH, SUM(ACTUAL_AMOUNT) AS AMT
            FROM   BUDGET_SMARTREP_ACTUALDETAIL
            WHERE  DEPARTMENT_CODE IN (SELECT DEPT_CODE FROM dept_codes)
            AND    PROJECT_CODE    = p_project_code
            AND    PERIOD_YEAR     = p_period_year - 1          -- ★ CHANGED: was p_period_year
            GROUP BY ACCOUNT_CODE, PERIOD_MONTH
        ),
        forecast_all AS (
            -- ★ CHANGED: map ด้วย PERIOD_YEAR เท่านั้น (ตัด FORECAST_TYPE ออกจาก GROUP BY/SELECT)
            --   window เลื่อนเป็น (p-1 .. p+2)
            SELECT ACCOUNT_CODE, PERIOD_MONTH, PERIOD_YEAR,
                   SUM(FORECAST_AMOUNT) AS AMT
            FROM   BUDGET_SMARTREP_FORECASTDETAIL
            WHERE  DEPARTMENT_CODE IN (SELECT DEPT_CODE FROM dept_codes)
            AND    PROJECT_CODE    = p_project_code
            AND    PERIOD_YEAR     IN (p_period_year - 1,
                                       p_period_year,
                                       p_period_year + 1,
                                       p_period_year + 2)
            GROUP BY ACCOUNT_CODE, PERIOD_MONTH, PERIOD_YEAR
        )
        SELECT
            a.GROUP_TYPE,
            a.ACCOUNT_CODE,
            a.ACCOUNT_NAME,
            a.MIS_REP_ALS_CODE,
            a.ACCOUNT_INDEX,
            m.PERIOD_MONTH,
            NVL(b.AMT, 0)    AS BUDGET_Y0,
            NVL(ac.AMT, 0)   AS ACTUAL_Y0,
            NVL(f0.AMT, 0)   AS FORECAST_Y0,
            NVL(f1.AMT, 0)   AS FORECAST_Y1,
            NVL(f2.AMT, 0)   AS FORECAST_Y2,
            NVL(f3.AMT, 0)   AS FORECAST_Y3
        FROM       BUDGET_SMARTREP_ACCOUNT a
        CROSS JOIN months m
        LEFT JOIN  budget_y0 b
               ON b.ACCOUNT_CODE = a.ACCOUNT_CODE AND b.PERIOD_MONTH = m.PERIOD_MONTH
        LEFT JOIN  actual_y0 ac
               ON ac.ACCOUNT_CODE = a.ACCOUNT_CODE AND ac.PERIOD_MONTH = m.PERIOD_MONTH
        LEFT JOIN  forecast_all f0                              -- ★ CHANGED: PERIOD_YEAR only, no FT
               ON f0.ACCOUNT_CODE = a.ACCOUNT_CODE AND f0.PERIOD_MONTH = m.PERIOD_MONTH
              AND f0.PERIOD_YEAR  = p_period_year - 1
        LEFT JOIN  forecast_all f1
               ON f1.ACCOUNT_CODE = a.ACCOUNT_CODE AND f1.PERIOD_MONTH = m.PERIOD_MONTH
              AND f1.PERIOD_YEAR  = p_period_year
        LEFT JOIN  forecast_all f2
               ON f2.ACCOUNT_CODE = a.ACCOUNT_CODE AND f2.PERIOD_MONTH = m.PERIOD_MONTH
              AND f2.PERIOD_YEAR  = p_period_year + 1
        LEFT JOIN  forecast_all f3
               ON f3.ACCOUNT_CODE = a.ACCOUNT_CODE AND f3.PERIOD_MONTH = m.PERIOD_MONTH
              AND f3.PERIOD_YEAR  = p_period_year + 2
        ORDER BY a.ACCOUNT_INDEX, a.ACCOUNT_CODE, m.PERIOD_MONTH;

    -- ─── Brain Panel ────────────────────────────────────────────
    OPEN p_brain_result FOR
        WITH dept_codes AS (
            SELECT DEPT_CODE
            FROM   BUDGET_SMARTREP_DEPT_MAP_DTL
            WHERE  MAP_ID = p_map_id
            AND    CURRENT_FLAG = 1
            AND    SYSDATE BETWEEN EFFECTIVE_START_DATE AND EFFECTIVE_END_DATE
        )
        SELECT
            ACCOUNT_CODE,
            CONTRACT_TYPE,
            CONTRACT_SUB_TYPE,
            PERIOD_YEAR,
            PERIOD_MONTH,
            (PERIOD_YEAR - p_period_year + 1) AS FORECAST_TYPE,   -- ★ CHANGED: remap ตามปีจริง (FY-relative)
            NVL(FORECAST_BUDGET, 0) AS FORECAST_BUDGET,
            NVL(FORECAST_AMOUNT, 0) AS FORECAST_AMOUNT,
            CONTRACT_START_DATE,
            CONTRACT_END_DATE,
            NVL(CONTRACT_DURATION_Y, 0)  AS CONTRACT_DURATION_Y,
            NVL(CONTRACT_TOTAL_VALUE, 0) AS CONTRACT_TOTAL_VALUE
        FROM   BUDGET_SMARTREP_CONTRACTDETAIL
        WHERE  DEPARTMENT_CODE IN (SELECT DEPT_CODE FROM dept_codes)
        AND    PROJECT_CODE    = p_project_code
        AND    ACCOUNT_CODE    = '60207001'
        AND    PERIOD_YEAR     IN (p_period_year - 1,            -- ★ CHANGED: window p-1 .. p+2
                                   p_period_year,
                                   p_period_year + 1,
                                   p_period_year + 2)
        ORDER BY CONTRACT_TYPE, CONTRACT_SUB_TYPE, PERIOD_YEAR, PERIOD_MONTH;

    -- ─── Asset Panel ────────────────────────────────────────────
    OPEN p_asset_result FOR
        WITH dept_codes AS (
            SELECT DEPT_CODE
            FROM   BUDGET_SMARTREP_DEPT_MAP_DTL
            WHERE  MAP_ID = p_map_id
            AND    CURRENT_FLAG = 1
            AND    SYSDATE BETWEEN EFFECTIVE_START_DATE AND EFFECTIVE_END_DATE
        )
        SELECT
            ACCOUNT_CODE,
            ASSET_SUB_TYPE,
            PERIOD_YEAR,
            PERIOD_MONTH,
            (PERIOD_YEAR - p_period_year + 1) AS FORECAST_TYPE,   -- ★ CHANGED: remap ตามปีจริง
            NVL(FORECAST_AMOUNT, 0)    AS FORECAST_AMOUNT,
            NVL(ASSET_LIFESPAN_Y, 0)   AS ASSET_LIFESPAN_Y
        FROM   BUDGET_SMARTREP_ASSETDETAIL
        WHERE  DEPARTMENT_CODE IN (SELECT DEPT_CODE FROM dept_codes)
        AND    PROJECT_CODE    = p_project_code
        AND    ACCOUNT_CODE    IN ('10604001','10605001','10606001',
                                    '10607001','10608001','10701001')
        AND    PERIOD_YEAR     IN (p_period_year - 1,            -- ★ CHANGED: window p-1 .. p+2
                                   p_period_year,
                                   p_period_year + 1,
                                   p_period_year + 2)
        ORDER BY ACCOUNT_CODE, ASSET_SUB_TYPE, PERIOD_YEAR, PERIOD_MONTH;

END GET_BUDGET_DETAIL_WEBAPP;
---------------------------------------------------------------------------------------------------------------------
PROCEDURE SP_CONFIRM_BUDGET_REQUEST(
    p_request_id   IN  NUMBER,
    p_file_id      IN  NUMBER,
    p_rows_merged  OUT NUMBER
)
IS
BEGIN
    -- ── MERGE REQUEST_DETAIL → FORECASTDETAIL ───────────────────────
    -- กฎสำคัญ:
    --   • ITEM_NAME IS NULL  = แถว OPEX หลัก (main grid) → ส่งเข้า FORECASTDETAIL
    --   • ITEM_NAME IS NOT NULL = Asset / Brain panel → ยังไม่ promote (Phase ถัดไป)
    --   • PERIOD_YEAR ใน FORECASTDETAIL = ปีเป้าหมาย = PERIOD_YEAR + FORECAST_TYPE
    --   • DEPARTMENT_CODE / ACCOUNT_CODE ตัดให้เหลือ 20 ตัว (length mismatch)
    --   • SUM per key เพื่อป้องกัน duplicate key ใน MERGE source
    -- ─────────────────────────────────────────────────────────────────
    MERGE INTO BUDGET_SMARTREP_FORECASTDETAIL tgt
    USING (
        SELECT
            p_file_id                                AS FILE_ID,
            SUBSTR(rd.DEPARTMENT_CODE, 1, 20)        AS DEPARTMENT_CODE,
            TRIM(UPPER(rd.PROJECT_CODE))             AS PROJECT_CODE,
            MAX(p.PROJECT_NAME)                      AS PROJECT_NAME,   -- NULL ถ้าหาไม่เจอ (orphan)
            SUBSTR(rd.ACCOUNT_CODE, 1, 20)           AS ACCOUNT_CODE,
            rd.PERIOD_YEAR + rd.FORECAST_TYPE        AS PERIOD_YEAR,    -- KEY TRANSFORM
            rd.PERIOD_MONTH                          AS PERIOD_MONTH,
            rd.FORECAST_TYPE                         AS FORECAST_TYPE,
            0                                        AS FORECAST_BUDGET, -- web app ไม่ได้แยก budget/amount
            SUM(NVL(rd.FORECAST_AMOUNT, 0))          AS FORECAST_AMOUNT
        FROM BUDGET_SMARTREP_REQUEST_DETAIL rd
        LEFT JOIN BUDGET_SMARTREP_PROJECT p
               ON TRIM(UPPER(p.PROJECT_CODE))  = TRIM(UPPER(rd.PROJECT_CODE))
              AND p.DEPARTMENT_CODE            = SUBSTR(rd.DEPARTMENT_CODE, 1, 20)
        WHERE rd.REQUEST_ID  = p_request_id
          AND rd.ITEM_NAME   IS NULL            -- OPEX rows เท่านั้น
          AND rd.FORECAST_AMOUNT IS NOT NULL    -- ไม่เก็บ zero-amount rows (ตาม schema)
        GROUP BY
            SUBSTR(rd.DEPARTMENT_CODE, 1, 20),
            TRIM(UPPER(rd.PROJECT_CODE)),
            SUBSTR(rd.ACCOUNT_CODE, 1, 20),
            rd.PERIOD_YEAR + rd.FORECAST_TYPE,
            rd.PERIOD_MONTH,
            rd.FORECAST_TYPE
    ) src
    ON (
        tgt.DEPARTMENT_CODE = src.DEPARTMENT_CODE
    AND tgt.PROJECT_CODE    = src.PROJECT_CODE
    AND tgt.ACCOUNT_CODE    = src.ACCOUNT_CODE
    AND tgt.PERIOD_YEAR     = src.PERIOD_YEAR
    AND tgt.PERIOD_MONTH    = src.PERIOD_MONTH
    AND tgt.FORECAST_TYPE   = src.FORECAST_TYPE
    )
    WHEN MATCHED THEN
        UPDATE SET
            tgt.FILE_ID         = src.FILE_ID,
            tgt.PROJECT_NAME    = NVL(src.PROJECT_NAME, tgt.PROJECT_NAME), -- ถ้า lookup ไม่เจอ ไม่ทับค่าเดิม
            tgt.FORECAST_BUDGET = src.FORECAST_BUDGET,
            tgt.FORECAST_AMOUNT = src.FORECAST_AMOUNT
    WHEN NOT MATCHED THEN
        INSERT (
            FILE_ID,
            DEPARTMENT_CODE,
            PROJECT_CODE,
            PROJECT_NAME,
            ACCOUNT_CODE,
            PERIOD_YEAR,
            PERIOD_MONTH,
            FORECAST_TYPE,
            FORECAST_BUDGET,
            FORECAST_AMOUNT
        )
        VALUES (
            src.FILE_ID,
            src.DEPARTMENT_CODE,
            src.PROJECT_CODE,
            src.PROJECT_NAME,
            src.ACCOUNT_CODE,
            src.PERIOD_YEAR,
            src.PERIOD_MONTH,
            src.FORECAST_TYPE,
            src.FORECAST_BUDGET,
            src.FORECAST_AMOUNT
        );

    p_rows_merged := SQL%ROWCOUNT;

EXCEPTION
    WHEN OTHERS THEN
        p_rows_merged := -1;
        RAISE;
END SP_CONFIRM_BUDGET_REQUEST;

---------------------------------------------------------------------------------------------------------------------

PROCEDURE SP_CREATE_PROJECT_WEBAPP (
    p_department_code IN  VARCHAR2,                 
    p_project_name    IN  VARCHAR2,                 
    p_fiscal_year     IN  NUMBER,                   
    p_budget_type     IN  VARCHAR2 DEFAULT 'Project',
    p_file_id         IN  NUMBER   DEFAULT 999999, 
    p_project_code    OUT VARCHAR2                 
) AS
    v_prefix  VARCHAR2(3);
    v_base    VARCHAR2(5);     -- prefix(3) + yy(2) เช่น 'GIT27'
    v_run     NUMBER;
    v_code    VARCHAR2(50);
    v_tries   PLS_INTEGER := 0;
BEGIN
    IF p_department_code IS NULL OR LENGTH(TRIM(p_department_code)) < 3 THEN
        RAISE_APPLICATION_ERROR(-20001, 'department_code ต้องยาวอย่างน้อย 3 ตัวอักษร');
    END IF;
    IF p_project_name IS NULL OR LENGTH(TRIM(p_project_name)) = 0 THEN
        RAISE_APPLICATION_ERROR(-20002, 'project_name ห้ามว่าง');
    END IF;

    v_prefix := UPPER(SUBSTR(TRIM(p_department_code), 1, 3));               
    v_base   := v_prefix || LPAD(TO_CHAR(MOD(p_fiscal_year, 100)), 2, '0');  

    LOOP
        v_tries := v_tries + 1;

        -- running 3 หลักถัดไป (scope: แผนกนี้ + budget_type + prefix+yy)
        SELECT NVL(MAX(TO_NUMBER(SUBSTR(PROJECT_CODE, LENGTH(v_base) + 1, 3))), 0) + 1
          INTO v_run
          FROM BUDGET_SMARTREP_PROJECT
         WHERE 1 = 1
        -- AND DEPARTMENT_CODE = p_department_code
           AND BUDGET_TYPE     = p_budget_type
           AND REGEXP_LIKE(PROJECT_CODE, '^' || v_base || '[0-9]{3}$');

        v_code := v_base || LPAD(TO_CHAR(v_run), 3, '0');                 

        BEGIN
            INSERT INTO BUDGET_SMARTREP_PROJECT
                (DEPARTMENT_CODE, BUDGET_TYPE, PROJECT_CODE, PROJECT_NAME, FILE_ID)
            VALUES
                (p_department_code, p_budget_type, v_code, p_project_name, p_file_id);
            EXIT;                                                          
        EXCEPTION
            WHEN DUP_VAL_ON_INDEX THEN        
                IF v_tries >= 10 THEN
                    RAISE_APPLICATION_ERROR(-20003,
                        'จัดสรร project code ไม่ได้สำหรับ ' || v_base || ' หลังลอง 10 ครั้ง');
                END IF;
        END;
    END LOOP;

    COMMIT;                                     
    p_project_code := v_code;
END SP_CREATE_PROJECT_WEBAPP;

---------------------------------------------------------------------------------------------------------------------

END PKG_BUDGET_SMARTREP_MANAGE;
/
