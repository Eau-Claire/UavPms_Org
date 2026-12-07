-- BƯỚC C — CHỈ SELECT trên DB thật (không ghi). Chạy SAU khi 7 migration V3 đã apply.
-- Chạy qua workflow .github/workflows/hcm-scope-data-v3.yml mode check (giao dịch READ ONLY, cuối ROLLBACK).
\set ON_ERROR_STOP on
\if :{?hcm_code}
\else
  \set hcm_code HCM
\endif
begin transaction read only;

\echo '== C1. 7 migration V3 trong __EFMigrationsHistory (mong đợi: 7 dòng, present = t)'
select m.id as "MigrationId", exists (select 1 from "__EFMigrationsHistory" h where h."MigrationId" = m.id) as present
from (values ('20261206151913_AddTransmissionLinesAndSpans'),          -- 201
             ('20261206170810_AddInspectionProjectsAndMissionSpans'),   -- 202
             ('20261206182030_AddFieldReportsAndAnomalyMedia'),         -- 203
             ('20261206233441_AddMaintenanceTicketV3FieldsAndReworks'), -- 204
             ('20261207010838_AddAnalystIndependentAiMediaStates'),     -- 205
             ('20261207070328_AddRegionIsActive'),                      -- 208
             ('20261207122619_AddRegionDescription')) m(id)             -- 209
order by 1;

\echo '== C2. DefectCategories (quyết định: chỉ BIRD_NEST = Thông thường; 4 lớp AI còn lại = Nghiêm trọng; OTHER = false, người nhập chọn)'
select "CategoryCode", "IsEmergencyClass",
       case "CategoryCode" when 'BIRD_NEST' then false when 'OTHER' then false
            when 'BROKEN_INSULATOR' then true when 'BROKEN_STRAND' then true
            when 'FLASHOVER' then true when 'FOREIGN_OBJECT' then true end as expected,
       "IsEmergencyClass" is distinct from
       case "CategoryCode" when 'BIRD_NEST' then false when 'OTHER' then false
            when 'BROKEN_INSULATOR' then true when 'BROKEN_STRAND' then true
            when 'FLASHOVER' then true when 'FOREIGN_OBJECT' then true end as lech
from "DefectCategories" order by "CategoryCode";

\echo '== C3. Gốc TP.HCM (mong đợi đúng 1 dòng cấp 1)'
select "Id", "Code", "Name", "Type", "IsActive", "IsDeleted" from "Regions" where "Code" = :'hcm_code';

\echo '== C4. Số user đang gán cấp TP.HCM (UserGeographicScopes trên dòng gốc)'
select count(distinct s."UserId") as users_on_hcm_root
from "UserGeographicScopes" s join "Regions" r on r."Id" = s."RegionId"
where r."Code" = :'hcm_code' and not s."IsDeleted";

\echo '== C5. Số UAV đang gắn cấp TP.HCM'
select count(*) as uavs_on_hcm_root
from "UAVs" u join "Regions" r on r."Id" = u."AssignedRegionId"
where r."Code" = :'hcm_code' and not u."IsDeleted";

\echo '== C6. Phường TP.HCM đang hoạt động + số cột/tuyến/UAV/user hiện có'
select w."Code", w."Name", w."IsActive", GeometryType(w."Geom") as geom_type,
       (select count(*) from "Towers" t where t."RegionId" = w."Id" and not t."IsDeleted") as towers,
       (select count(*) from "TransmissionLines" l where l."RegionId" = w."Id" and not l."IsDeleted") as lines,
       (select count(*) from "UAVs" u where u."AssignedRegionId" = w."Id" and not u."IsDeleted") as uavs,
       (select count(*) from "UserGeographicScopes" s where s."RegionId" = w."Id" and not s."IsDeleted") as users
from "Regions" w join "Regions" p on p."Id" = w."ParentId"
where p."Code" = :'hcm_code' and not w."IsDeleted" order by w."Code";

\echo '== C7. Cột chưa thuộc tuyến (TransmissionLineId IS NULL), kèm vùng hiện gắn'
select t."TowerCode", r."Code" as region_code, r."Type" as region_type, t."IsActive",
       round(ST_Y(t."Geom")::numeric, 3) as lat3, round(ST_X(t."Geom")::numeric, 3) as lon3  -- làm tròn ~100 m, không lộ tọa độ thô
from "Towers" t join "Regions" r on r."Id" = t."RegionId"
where t."TransmissionLineId" is null and not t."IsDeleted"
order by r."Code", t."TowerCode";

\echo '== C8. Tuyến/cột/dự án đang gắn thẳng cấp TP.HCM (vi phạm luật 209, script dữ liệu phải chuyển)'
select 'TransmissionLines' as tbl, count(*) from "TransmissionLines" l join "Regions" r on r."Id" = l."RegionId" where r."Code" = :'hcm_code' and not l."IsDeleted"
union all select 'Towers', count(*) from "Towers" t join "Regions" r on r."Id" = t."RegionId" where r."Code" = :'hcm_code' and not t."IsDeleted"
union all select 'InspectionProjects(open)', count(*) from "InspectionProjects" p join "Regions" r on r."Id" = p."RegionId" where r."Code" = :'hcm_code' and p."Status" in ('Draft','Active');

\echo '== C9. Tuyến có cột lệch vùng (nguồn TOWER_LINE_REGION_MISMATCH)'
select l."LineCode", rl."Code" as line_region, rt."Code" as tower_region, count(*) as towers
from "Towers" t join "TransmissionLines" l on l."Id" = t."TransmissionLineId"
join "Regions" rl on rl."Id" = l."RegionId" join "Regions" rt on rt."Id" = t."RegionId"
where t."RegionId" <> l."RegionId" and not t."IsDeleted"
group by 1, 2, 3 order by 1;

\echo '== C10. Vùng ngoài TP.HCM còn hoạt động / user chỉ có vùng ngoài HCM'
select count(*) filter (where "IsActive") as non_hcm_active, count(*) filter (where "IsDeleted") as non_hcm_soft_deleted
from "Regions" r
where r."Code" <> :'hcm_code'
  and r."ParentId" is distinct from (select "Id" from "Regions" where "Code" = :'hcm_code');
select count(*) as users_only_outside_hcm from (
  select s."UserId" from "UserGeographicScopes" s join "Regions" r on r."Id" = s."RegionId"
  left join "Regions" p on p."Id" = r."ParentId"
  where not s."IsDeleted" group by s."UserId"
  having bool_and(r."Code" <> :'hcm_code' and coalesce(p."Code", '') <> :'hcm_code')) x;

rollback;
