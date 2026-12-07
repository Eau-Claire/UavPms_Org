-- SCRIPT DỮ LIỆU THẬT TP.HCM (Đợt 1, demo 12/12). Ghi thật chỉ khi Human Owner duyệt kết quả dry-run.
-- Điều kiện: 7 migration V3 đã apply (Regions.IsActive tồn tại) + đã đọc kết quả prod_v3_check_select_only.sql.
-- Chạy qua workflow .github/workflows/hcm-scope-data-v3.yml (mode dry-run | apply; apply có pg_dump trước).
-- Mặc định DRY-RUN: chạy hết rồi ROLLBACK. Chỉ COMMIT khi -v apply=true.
-- Dựa trên data-demo/clean_hcm_only_and_add_lines.sql (bản local), đã chỉnh:
--   * Vùng ngoài HCM: IsActive=false, giữ IsDeleted=false (không ẩn bằng IsDeleted).
--   * User/UAV gắn cấp TP.HCM -> phường vận hành.
--   * Chia cột theo phường thật TRƯỚC khi gom tuyến (tránh TOWER_LINE_REGION_MISMATCH).
--   * Chuẩn hóa DefectCategories.IsEmergencyClass.
--   * BỎ bước 6 bản local (sinh 2 tuyến/phường bằng tọa độ tạo ra) — đó là dữ liệu giả, cấm trên DB thật.
\set ON_ERROR_STOP on
\if :{?hcm_code}
\else
  \set hcm_code HCM
\endif
\if :{?voltage_kv}
\else
  \set voltage_kv 110
\endif
\if :{?apply}
\else
  \set apply false
\endif
begin;
-- psql không thay biến trong khối DO $$; truyền qua GUC cục bộ giao dịch.
select set_config('uavpms.voltage_kv', :'voltage_kv', true);

-- 0) Chốt gốc TP.HCM và danh sách phường. Sai giả định -> dừng cả giao dịch.
create temp table hcm_root on commit drop as
  select "Id" from "Regions" where "Code" = :'hcm_code' and "Type" in ('City','Province') and not "IsDeleted";
create temp table hcm_wards on commit drop as
  select "Id", "Code", "Name", "Geom" from "Regions"
  where "ParentId" = (select "Id" from hcm_root) and "Type" in ('Ward','Commune') and not "IsDeleted";
create temp table nonhcm on commit drop as
  select "Id" from "Regions"
  where not "IsDeleted" and "Id" not in (select "Id" from hcm_root) and "Id" not in (select "Id" from hcm_wards);
do $$
begin
  if (select count(*) from hcm_root) <> 1 then raise exception 'HCM_ROOT_NOT_UNIQUE'; end if;
  if (select count(*) from hcm_wards) = 0 then raise exception 'HCM_HAS_NO_WARD'; end if;
  if exists (select 1 from hcm_wards where "Geom" is null) then raise exception 'HCM_WARD_WITHOUT_GEOM'; end if;
end $$;

-- 1) Chuẩn hóa mức lỗi: chỉ BIRD_NEST Thông thường; 4 lớp AI còn lại Nghiêm trọng; OTHER để false (người nhập chọn).
update "DefectCategories" set "IsEmergencyClass" = ("CategoryCode" in ('BROKEN_INSULATOR','BROKEN_STRAND','FLASHOVER','FOREIGN_OBJECT'))
 where "CategoryCode" in ('BIRD_NEST','BROKEN_INSULATOR','BROKEN_STRAND','FLASHOVER','FOREIGN_OBJECT','OTHER')
   and "IsEmergencyClass" is distinct from ("CategoryCode" in ('BROKEN_INSULATOR','BROKEN_STRAND','FLASHOVER','FOREIGN_OBJECT'));
do $$ begin
  if (select count(*) from "DefectCategories" where "CategoryCode" in ('BIRD_NEST','BROKEN_INSULATOR','BROKEN_STRAND','FLASHOVER','FOREIGN_OBJECT','OTHER')) <> 6
  then raise exception 'DEFECT_CATEGORIES_INCOMPLETE'; end if;
end $$;

-- 2) Ngoài HCM: ngừng hoạt động (không xóa). Lịch sử dự án Completed giữ nguyên.
update "Spans" s set "IsActive" = false, "UpdatedAt" = now() from "TransmissionLines" l
 where l."Id" = s."TransmissionLineId" and l."RegionId" in (select "Id" from nonhcm) and s."IsActive";
update "Towers" set "IsActive" = false, "UpdatedAt" = now() where "RegionId" in (select "Id" from nonhcm) and "IsActive";
update "TransmissionLines" set "IsActive" = false, "UpdatedAt" = now() where "RegionId" in (select "Id" from nonhcm) and "IsActive";
update "InspectionProjects" set "Status" = 'Cancelled', "EarlyCloseReason" = 'Ngoài phạm vi TP.HCM (thu hẹp phạm vi vận hành)',
       "ClosedAt" = now(), "UpdatedAt" = now(), "Version" = "Version" + 1
 where "RegionId" in (select "Id" from nonhcm) and "Status" in ('Draft','Active');
update "Regions" set "IsActive" = false, "IsDeleted" = false, "UpdatedAt" = now()
 where "Id" in (select "Id" from nonhcm) and "IsActive";

-- 3) User gán cấp TP.HCM: cấp đủ các phường HCM (giữ nguyên tầm nhìn cũ), rồi gỡ gán cấp gốc.
insert into "UserGeographicScopes"("Id","UserId","RegionId","CreatedAt","IsDeleted")
select gen_random_uuid(), s."UserId", w."Id", now(), false
from "UserGeographicScopes" s cross join hcm_wards w
where s."RegionId" = (select "Id" from hcm_root) and not s."IsDeleted"
  and not exists (select 1 from "UserGeographicScopes" x where x."UserId" = s."UserId" and x."RegionId" = w."Id" and not x."IsDeleted");
update "UserGeographicScopes" set "IsDeleted" = true, "DeletedAt" = now()
 where "RegionId" = (select "Id" from hcm_root) and not "IsDeleted";
-- Gán vùng ngoài HCM: chỉ gỡ khi user vẫn còn ít nhất 1 phường HCM (không để ai mất hết quyền).
update "UserGeographicScopes" s set "IsDeleted" = true, "DeletedAt" = now()
 where s."RegionId" in (select "Id" from nonhcm) and not s."IsDeleted"
   and exists (select 1 from "UserGeographicScopes" x where x."UserId" = s."UserId" and not x."IsDeleted"
               and x."RegionId" in (select "Id" from hcm_wards));

-- 4) UAV gắn cấp TP.HCM -> chia vòng tròn cho các phường, ưu tiên phường đang ít UAV nhất.
with u as (select u."Id", row_number() over (order by u."UavCode") - 1 as rn
           from "UAVs" u where u."AssignedRegionId" = (select "Id" from hcm_root) and not u."IsDeleted"),
     w as (select w."Id", row_number() over (order by (select count(*) from "UAVs" x where x."AssignedRegionId" = w."Id" and not x."IsDeleted"), w."Code") - 1 as rn,
                  count(*) over () as n
           from hcm_wards w)
update "UAVs" t set "AssignedRegionId" = w."Id", "UpdatedAt" = now()
from u join w on w.rn = u.rn % w.n where t."Id" = u."Id";

-- 5) CHIA CỘT THEO PHƯỜNG THẬT (trước khi gom tuyến).
-- Phường thật = phường chứa cột (nếu Geom phường là polygon), không thì phường có tâm gần nhất.
create temp table tower_ward on commit drop as
select t."Id" as tower_id, t."TransmissionLineId" as line_id,
       (select w."Id" from hcm_wards w
        order by ST_Contains(w."Geom", t."Geom") desc, ST_Distance(ST_Centroid(w."Geom")::geography, t."Geom"::geography)
        limit 1) as ward_id
from "Towers" t
where not t."IsDeleted" and t."Geom" is not null
  and t."RegionId" in (select "Id" from hcm_root union all select "Id" from hcm_wards);

-- 5a) Cột chưa thuộc tuyến: gán đúng phường thật.
update "Towers" t set "RegionId" = tw.ward_id, "UpdatedAt" = now()
from tower_ward tw where t."Id" = tw.tower_id and tw.line_id is null and t."RegionId" <> tw.ward_id;

-- 5b) Tuyến đã có nhưng gắn cấp TP.HCM: chuyển cả tuyến về phường chứa đa số cột của nó, cột của tuyến theo cùng phường
--     (luật 1 tuyến = 1 phường; không cắt tuyến đang có lịch sử nhiệm vụ).
with major as (
  select distinct on (tw.line_id) tw.line_id, tw.ward_id
  from tower_ward tw where tw.line_id is not null
  group by tw.line_id, tw.ward_id order by tw.line_id, count(*) desc)
update "TransmissionLines" l set "RegionId" = m.ward_id, "UpdatedAt" = now()
from major m where l."Id" = m.line_id and l."RegionId" = (select "Id" from hcm_root);
update "Towers" t set "RegionId" = l."RegionId", "UpdatedAt" = now()
from "TransmissionLines" l
where l."Id" = t."TransmissionLineId" and not t."IsDeleted" and t."RegionId" <> l."RegionId"
  and l."RegionId" in (select "Id" from hcm_wards);

-- 6) GOM TUYẾN: mỗi phường có cột lẻ -> 1 tuyến mới từ chính các cột thật đó (không sinh tọa độ).
--    Thứ tự cột theo trục trải rộng hơn (Đông-Tây hoặc Bắc-Nam); khoảng cột nối liền kề.
do $$
declare
  ward record; t record; line_id uuid; code text; seq int; prev_id uuid; prev_geom geometry; horiz boolean;
begin
  for ward in
    select w."Id", w."Code", w."Name" from hcm_wards w
    where exists (select 1 from "Towers" x where x."RegionId" = w."Id" and x."TransmissionLineId" is null and not x."IsDeleted")
    order by w."Code"
  loop
    code := left('LN-' || ward."Code", 50);
    if exists (select 1 from "TransmissionLines" where "LineCode" = code and not "IsDeleted") then
      raise exception 'LINE_CODE_EXISTS %', code;
    end if;
    line_id := gen_random_uuid();
    insert into "TransmissionLines"("Id","RegionId","LineCode","Name","VoltageKv","Description","IsActive","CreatedAt","IsDeleted")
    values (line_id, ward."Id", code, left('Tuyến ' || ward."Name", 150), current_setting('uavpms.voltage_kv')::int,
            left('Gom từ các vị trí cột hiện có thuộc ' || ward."Name" || ', TP. Hồ Chí Minh.', 500), true, now(), false);
    select (max(ST_X("Geom")) - min(ST_X("Geom"))) >= (max(ST_Y("Geom")) - min(ST_Y("Geom"))) into horiz
    from "Towers" where "RegionId" = ward."Id" and "TransmissionLineId" is null and not "IsDeleted";
    seq := 0; prev_id := null;
    for t in
      select "Id", "TowerCode", "Geom" from "Towers"
      where "RegionId" = ward."Id" and "TransmissionLineId" is null and not "IsDeleted"
      order by case when horiz then ST_X("Geom") else ST_Y("Geom") end, "TowerCode"
    loop
      seq := seq + 1;
      update "Towers" set "TransmissionLineId" = line_id, "SequenceOrder" = seq, "UpdatedAt" = now() where "Id" = t."Id";
      if prev_id is not null then
        insert into "Spans"("Id","TransmissionLineId","FromTowerId","ToTowerId","SpanCode","SequenceOrder","Geom","LengthMeters","IsActive","CreatedAt","IsDeleted")
        select gen_random_uuid(), line_id, prev_id, t."Id", left(code || ':' || p."TowerCode" || '-' || t."TowerCode", 100), seq - 1,
               ST_MakeLine(prev_geom, t."Geom"), ST_Distance(prev_geom::geography, t."Geom"::geography), true, now(), false
        from "Towers" p where p."Id" = prev_id;
      end if;
      prev_id := t."Id"; prev_geom := t."Geom";
    end loop;
  end loop;
end $$;

-- 7) Kiểm tra sau ghi (trong cùng giao dịch). Còn vi phạm -> dừng.
do $$
begin
  if exists (select 1 from "UAVs" where "AssignedRegionId" = (select "Id" from hcm_root) and not "IsDeleted") then raise exception 'UAV_STILL_ON_HCM_ROOT'; end if;
  if exists (select 1 from "UserGeographicScopes" where "RegionId" = (select "Id" from hcm_root) and not "IsDeleted") then raise exception 'USER_STILL_ON_HCM_ROOT'; end if;
  if exists (select 1 from "Towers" t join "TransmissionLines" l on l."Id" = t."TransmissionLineId" where t."RegionId" <> l."RegionId" and not t."IsDeleted") then raise exception 'TOWER_LINE_REGION_MISMATCH'; end if;
  if exists (select 1 from "Regions" where "Id" in (select "Id" from nonhcm) and ("IsActive" or "IsDeleted")) then raise exception 'NON_HCM_REGION_STATE'; end if;
end $$;

\echo '== Kết quả (dry-run hoặc thật)'
select w."Code", (select count(*) from "Towers" t where t."RegionId" = w."Id" and not t."IsDeleted") towers,
       (select count(*) from "TransmissionLines" l where l."RegionId" = w."Id" and not l."IsDeleted") lines,
       (select count(*) from "UAVs" u where u."AssignedRegionId" = w."Id" and not u."IsDeleted") uavs,
       (select count(*) from "UserGeographicScopes" s where s."RegionId" = w."Id" and not s."IsDeleted") users
from hcm_wards w order by 1;
select "CategoryCode", "IsEmergencyClass" from "DefectCategories" order by 1;

\if :apply
  commit;
  \echo 'APPLIED'
\else
  rollback;
  \echo 'DRY-RUN: đã ROLLBACK. Chạy mode apply sau khi Human Owner duyệt.'
\endif
