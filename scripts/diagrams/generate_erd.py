# -*- coding: utf-8 -*-
"""Sinh ERD (.drawio) tu EF Core model snapshot cua OperationsService.

    python3 scripts/diagrams/generate_erd.py [duong_dan_snapshot.cs]

Ghi ra docs/diagrams/ERD_Conceptual_v3.drawio va ERD_Physical_v3.drawio.
Snapshot la schema dang song, nen chay lai script nay moi khi co migration moi.
"""
import re, sys, html
from pathlib import Path
from collections import OrderedDict

REPO = Path(__file__).resolve().parents[2]
DEFAULT_SNAPSHOT = (REPO / 'Services/OperationsService/UavPms.OperationsService.Infrastructure'
                         / 'Migrations/ApplicationDbContextModelSnapshot.cs')
OUT_DIR = REPO / 'docs/diagrams'

import re, json, sys
from collections import OrderedDict

SNAP = Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT_SNAPSHOT
s = SNAP.read_text(encoding='utf-8-sig')

# Cat moi khoi modelBuilder.Entity("...")
parts = s.split('modelBuilder.Entity(')
blocks = []
for p in parts[1:]:
    m = re.match(r'\s*"([^"]+)"', p)
    if m:
        blocks.append((m.group(1), p))

TYPE_MAP = {
    'Guid': 'uuid', 'Guid?': 'uuid', 'string': 'text', 'int': 'int', 'int?': 'int',
    'long': 'bigint', 'long?': 'bigint', 'bool': 'bool', 'bool?': 'bool',
    'DateTime': 'timestamptz', 'DateTime?': 'timestamptz',
    'double': 'double', 'double?': 'double', 'decimal': 'numeric', 'decimal?': 'numeric',
    'Point': 'geometry(Point,4326)', 'LineString': 'geometry(LineString,4326)',
}

ents = OrderedDict()   # clr -> dict
rels = []              # (child_clr, parent_clr, cols, nav, required, ondelete)

for clr, body in blocks:
    short = clr.split('.')[-1]
    e = ents.setdefault(clr, {'short': short, 'table': None, 'props': OrderedDict(),
                              'pk': [], 'uniques': [], 'checks': [], 'check_sql': [], 'owner': None})
    t = re.search(r'\.ToTable\("([^"]+)"', body)
    if t:
        e['table'] = t.group(1)

    # properties
    for pm in re.finditer(r'b\.(?:Property|IndexerProperty)<([^>]+)>\("([^"]+)"\)((?:\s*\.[^;]*?)?);', body):
        ctype, name, tail = pm.group(1), pm.group(2), pm.group(3) or ''
        col = re.search(r'\.HasColumnType\("([^"]+)"\)', tail)
        maxlen = re.search(r'\.HasMaxLength\((\d+)\)', tail)
        req = '.IsRequired()' in tail
        if col:
            ct = col.group(1)
            ct = (ct.replace('character varying', 'varchar')
                    .replace('timestamp with time zone', 'timestamptz')
                    .replace('double precision', 'double')
                    .replace('integer', 'int').replace('boolean', 'bool'))
        else:
            ct = TYPE_MAP.get(ctype, ctype)
        if maxlen and 'varchar' in ct and '(' not in ct:
            ct = f'varchar({maxlen.group(1)})'
        nullable = ctype.endswith('?') or (ctype == 'string' and not req)
        e['props'][name] = {'type': ct, 'null': nullable}

    k = re.search(r'b\.HasKey\(([^)]*)\)', body)
    if k:
        e['pk'] = re.findall(r'"([^"]+)"', k.group(1))

    for um in re.finditer(r'b\.HasIndex\(([^)]*)\)((?:\s*\.[^;]*?)?);', body):
        if '.IsUnique()' in (um.group(2) or ''):
            e['uniques'].append(re.findall(r'"([^"]+)"', um.group(1)))

    for cm in re.finditer(r'HasCheckConstraint\("([^"]+)", "((?:[^"\\]|\\.)*)"\)', body):
        e['checks'].append(cm.group(1))
        e['check_sql'].append(cm.group(2).replace('\\"', '"'))

    # relationships
    for hm in re.finditer(r'b\.HasOne\("([^"]+)"(?:\s*,\s*(?:"([^"]+)"|null))?\)((?:\s|\S)*?);', body):
        target, nav, tail = hm.group(1), hm.group(2), hm.group(3)
        fk = re.search(r'\.HasForeignKey\(([^)]*)\)', tail)
        if not fk:
            continue
        # Quan he 1:1 ghi HasForeignKey("Namespace.Entity", "Cot"): bo tham so ten lop.
        cols = [c for c in re.findall(r'"([^"]+)"', fk.group(1)) if '.' not in c]
        od = re.search(r'DeleteBehavior\.(\w+)', tail)
        rels.append({'child': clr, 'parent': target, 'cols': cols, 'nav': nav,
                     'required': '.IsRequired()' in tail,
                     'ondelete': od.group(1) if od else 'ClientSetNull',
                     'many': '.WithMany(' in tail})
    for om in re.finditer(r'b\.OwnsOne\("([^"]+)"', body):
        pass
    on = re.search(r'b\.HasOwner|b\.WithOwner\(', body)

# owned types (no ToTable) -> attach to owner table via navigation; EF writes them as
# separate entity blocks named Owner.Nav#Type
tables = {c: e for c, e in ents.items() if e['table']}
by_table = {}
for c, e in tables.items():
    by_table.setdefault(e['table'], []).append((c, e))



GROUPS = OrderedDict([
 ('Identity, RBAC & Audit', ['Users','Roles','UserRoles','RefreshTokens','TrustedDevices','UserGeographicScopes','AuditLogs']),
 ('Assets & Grid', ['Regions','TransmissionLines','Towers','Spans']),
 ('UAV Fleet', ['UAVs','DroneFlightControllers','DroneTechnicalInspections','DroneTechnicalMetrics']),
 ('Projects & Pre-Mission', ['InspectionProjects','InspectionProjectLines','PreMissionAssessments','PreMissionAssessmentTowers','PreMissionAssessmentPersonnel','PreMissionAssessmentDrones']),
 ('Missions', ['Missions','MissionAssignments','MissionTargets','MissionPriorityDefects','MissionCheckIns','MissionFlightLogs','MissionCommunicationLogs','ResourceBookings','IncidentReports']),
 ('AI Inspection & Review', ['InspectionMedia','AIAnalysisRuns','DefectCategories','DetectedAnomalies','AnomalyMedia']),
 ('Maintenance', ['MaintenanceTickets','MaintenanceTicketReworks','MaintenanceProofs']),
 ('Reports, Notify & System', ['Reports','ReportMissions','Notifications','SystemSettings','OutboxMessages','ProcessedInboxEvents']),
])

AUDIT = ['CreatedAt', 'CreatedBy', 'UpdatedAt', 'UpdatedBy', 'IsDeleted', 'DeletedAt']

ROW_H, HEAD_H, PAD = 22, 30, 60

def esc(s):
    return html.escape(s, quote=True)

def enum_values(e):
    """Cot -> 'A/B/C' lay tu CHECK "Cot" IN ('A', 'B', 'C') cua bang."""
    out = {}
    for sql in e['check_sql']:
        m = re.fullmatch(r'(?:"(\w+)" IS NULL OR )?"(\w+)" IN \(([^)]*)\)', sql)
        if m and (m.group(1) in (None, m.group(2))):
            out[m.group(2)] = '/'.join(re.findall(r"'([^']*)'", m.group(3)))
    return out


def rows_of(t, physical):
    """Physical: moi cot la (kieu, ten, khoa, ghi chu) nhu bang thiet ke CSDL."""
    e = ents[clr_of[t]]
    if not physical:
        return []
    pk = e['pk']
    uniq = {c for u in e['uniques'] if len(u) == 1 for c in u}
    enums = enum_values(e)
    out = []
    for name in pk + [n for n in e['props'] if n not in pk and n not in AUDIT]:
        p = e['props'][name]
        fk = fk_cols.get(t, {}).get(name)
        keys = (['PK'] if name in pk else []) + (['FK'] if fk else []) + (['UK'] if name in uniq and name not in pk else [])
        notes = (['NULL'] if p['null'] else []) + (['→ ' + '/'.join(sorted(fk))] if fk else [])
        if name in enums:
            notes.append(enums[name])
        out.append((p['type'], name, ', '.join(keys), '; '.join(notes)))
    if any(a in e['props'] for a in AUDIT):
        out.append(('audit', '6 cột audit', '', 'CreatedAt/By, UpdatedAt/By, IsDeleted, DeletedAt'))
    return out


CHAR_W, NOTE_MAX = 7, 300


def grid_of(rws):
    """Do rong 4 cot (cot ghi chu xuong dong khi qua dai) va chieu cao tung dong."""
    cols = [max([len(r[i]) for r in rws] + [2]) * CHAR_W + 20 for i in range(4)]
    cols[3] = min(cols[3], NOTE_MAX)
    heights = [ROW_H * max(1, -(-(len(r[3]) * CHAR_W + 20) // cols[3])) for r in rws]
    return cols, heights


# Conceptual chi ve thuc the cot loi (xuong song nghiep vu 5 luong chinh).
# Physical van ve du 43 bang. Them/bot o day neu muon doi pham vi so do khai niem.
CORE = [
    'Users', 'Roles', 'UserGeographicScopes',
    'Regions', 'TransmissionLines', 'Towers', 'Spans',
    'UAVs', 'InspectionProjects', 'PreMissionAssessments',
    'Missions', 'MissionAssignments', 'MissionTargets', 'MissionCheckIns', 'MissionFlightLogs',
    'InspectionMedia', 'AIAnalysisRuns', 'DefectCategories', 'DetectedAnomalies',
    'MaintenanceTickets', 'Reports', 'Notifications',
]

def entity_name(table: str) -> str:
    """Towers -> TOWER, AIAnalysisRuns -> AI_ANALYSIS_RUN, InspectionMedia -> INSPECTION_MEDIA."""
    w = table
    if w.endswith('ies'):
        w = w[:-3] + 'y'
    elif w.endswith('sses') or w.endswith('ses'):
        w = w[:-2]
    elif w.endswith('s') and not w.endswith('ss'):
        w = w[:-1]
    parts = re.split(r'(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])', w)
    return '_'.join(x.upper() for x in parts if x)


def edge_label(nav, cols):
    raw = nav or '+'.join(cols)
    parts = re.split(r'(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])', raw)
    return '_'.join(x.lower() for x in parts if x)

def size_of(rows, t, physical):
    if not physical:
        return 220, HEAD_H
    cols, heights = grid_of(rows)
    return max(sum(cols), len(t) * CHAR_W + 40), HEAD_H + sum(heights)


# Boi so toi thieu cua canh N:N la luat nghiep vu, snapshot khong the hien duoc.
# (dau nguon, dau dich) theo thu tu ten bang: InspectionProjects -> TransmissionLines.
# Du an co 1..n tuyen (BE-REQ-230 FR-001); tuyen thuoc 0..n du an.
NN_CARDINALITY = {
    'InspectionProjectLines': ('ERzeroToMany', 'ERoneToMany'),
}


def bridged_many_to_many(core):
    """Bang noi thuan bi an khoi so do khai niem -> noi thang 2 ben bang mot canh N:N.

    Nhan dien bang noi: dung 2 FK mot cot tro toi 2 thuc the core khac nhau, va cap cot FK do
    chinh la khoa chinh hoac mot unique index (tuc la cap doi la duy nhat).
    Khong co buoc nay thi ROLE bi mo coi, vi no chi noi voi USER qua UserRoles.
    """
    single = {}
    for r in rels:
        if len(r['cols']) == 1:
            single.setdefault(tbl[r['child']], {})[r['cols'][0]] = tbl[r['parent']]
    out = []
    for t, cols in sorted(single.items()):
        if t in core:
            continue
        tgts = set(cols.values())
        if len(cols) != 2 or len(tgts) != 2 or not tgts <= core:
            continue
        e = ents[clr_of[t]]
        if set(cols) not in [set(e['pk'])] + [set(u) for u in e['uniques']]:
            continue
        a, b = sorted(tgts)
        out.append((a, b, t))
    return out

def layered_layout(physical):
    """Xep tang nhu ban ve tay: thuc the "cha" o tren, thuc the phu thuoc tut xuong duoi.

    Tang = duong di dai nhat tu mot thuc the khong co cha (REGION, USER, ROLE...).
    Trong moi tang, sap theo trung binh vi tri cac cha (barycenter) de bot day cheo nhau.
    """
    nodes = sorted(set(tbl.values()) if physical else set(CORE))
    if not physical:
        thieu = [t for t in CORE if t not in set(tbl.values())]
        if thieu:
            raise SystemExit('CORE co bang khong ton tai trong schema: ' + ', '.join(thieu))
    parents = {t: set() for t in nodes}
    children = {t: set() for t in nodes}
    for r in rels:
        ct, pt = tbl[r['child']], tbl[r['parent']]
        if ct == pt or ct not in parents or pt not in parents:
            continue                      # FK tu tro, hoac canh cham bang ngoai pham vi
        parents[ct].add(pt)
        children[pt].add(ct)
    # Canh N:N tong hop chi de VE, khong dua vao viec xep tang: huong cua no la quy uoc
    # (sap xep theo ten), dua vao se day TOWER xuong duoi PRE_MISSION_ASSESSMENT.

    # Schema co vong (UAV <-> DRONE_TECHNICAL_INSPECTION), ma vong thi khong xep tang duoc.
    # Tim thanh phan lien thong manh (Tarjan), bo cac canh nam trong cung mot vong,
    # phan con lai la DAG nen tang luon nhat quan: con khong bao gio nam tren cha.
    index, low, onstack, stack, comp, counter = {}, {}, {}, [], {}, [0]
    def strongconnect(v):
        work = [(v, iter(children[v]))]
        index[v] = low[v] = counter[0]; counter[0] += 1
        stack.append(v); onstack[v] = True
        while work:
            node, it = work[-1]
            advanced = False
            for w in it:
                if w not in index:
                    index[w] = low[w] = counter[0]; counter[0] += 1
                    stack.append(w); onstack[w] = True
                    work.append((w, iter(children[w])))
                    advanced = True
                    break
                if onstack.get(w):
                    low[node] = min(low[node], index[w])
            if advanced:
                continue
            work.pop()
            if work:
                low[work[-1][0]] = min(low[work[-1][0]], low[node])
            if low[node] == index[node]:
                while True:
                    w = stack.pop(); onstack[w] = False; comp[w] = node
                    if w == node:
                        break
    for v in nodes:
        if v not in index:
            strongconnect(v)

    dag_parents = {t: {p for p in parents[t] if comp[p] != comp[t]} for t in nodes}

    members = {}
    for t in nodes:
        members.setdefault(comp[t], []).append(t)

    # Noi long tang, roi keo cac bang cung mot vong ve chung tang; lap lai den khi on dinh,
    # neu khong con cua chung se bi ket o tang cao hon chinh no.
    layer = {t: 0 for t in nodes}
    for _ in range(len(nodes) + 2):
        moved = False
        for _ in range(len(nodes) + 1):
            changed = False
            for t in nodes:
                want = max([layer[p] + 1 for p in dag_parents[t]], default=0)
                if want > layer[t]:
                    layer[t], changed = want, True
            if not changed:
                break
        else:
            raise SystemExit('Xep tang khong hoi tu — kiem tra lai viec bo vong.')
        for grp in members.values():
            top = max(layer[x] for x in grp)
            for x in grp:
                if layer[x] != top:
                    layer[x], moved = top, True
        if not moved:
            break

    rows = {}
    for t in nodes:
        rows.setdefault(layer[t], []).append(t)
    for lv in rows:
        rows[lv].sort()

    # Barycenter: vai luot xuoi roi nguoc, du de go phan lon day cheo.
    pos = {t: i for lv in rows for i, t in enumerate(rows[lv])}
    for sweep in range(6):
        order = sorted(rows) if sweep % 2 == 0 else sorted(rows, reverse=True)
        for lv in order:
            ref = dag_parents if sweep % 2 == 0 else children
            def key(t):
                near = [pos[x] for x in ref[t] if x in pos]
                return (sum(near) / len(near)) if near else pos[t]
            rows[lv].sort(key=key)
            for i, t in enumerate(rows[lv]):
                pos[t] = i

    GAP_X, GAP_Y = 60, 110
    placed, y = {}, 60
    widths = {}
    for t in nodes:
        rws = rows_of(t, physical)
        widths[t] = (*size_of(rws, t, physical), rws)
    total_w = max(sum(widths[t][0] + GAP_X for t in rows[lv]) for lv in rows)
    for lv in sorted(rows):
        line = rows[lv]
        line_w = sum(widths[t][0] + GAP_X for t in line) - GAP_X
        x = 40 + (total_w - line_w) / 2
        hmax = 40
        for t in line:
            w, h, rws = widths[t]
            h = max(h, 40)
            placed[t] = (int(x), int(y), w, h, rws)
            x += w + GAP_X
            hmax = max(hmax, h)
        y += hmax + GAP_Y
    return placed


CELL_STYLE = ('rounded=0;whiteSpace=wrap;html=1;fillColor=none;strokeColor=#000000;fontColor=#000000;'
              'fontFamily=Helvetica;fontSize=11;align=left;verticalAlign=middle;spacingLeft=6;'
              'movable=0;connectable=0;')


def grid_cells(tid, rws, table_w):
    """Ve luoi 4 cot kieu | ten | khoa | ghi chu; cot ghi chu gian het phan con lai."""
    cols, heights = grid_of(rws)
    cols[3] += table_w - sum(cols)
    out, y = [], HEAD_H
    for j, (row, h) in enumerate(zip(rws, heights)):
        x = 0
        for c, (text, cw) in enumerate(zip(row, cols)):
            out.append(f'          <mxCell id="{tid}r{j}c{c}" value="{esc(text)}" style="{CELL_STYLE}" '
                       f'vertex="1" parent="{tid}">')
            out.append(f'            <mxGeometry x="{x}" y="{y}" width="{cw}" height="{h}" as="geometry" />')
            out.append('          </mxCell>')
            x += cw
        y += h
    return out


def build(physical, path, title):
    placed = layered_layout(physical)
    out = []
    out.append('<mxfile host="app.diagrams.net" type="device">')
    out.append(f'  <diagram name="{esc(title)}" id="erd-v3">')
    out.append('    <mxGraphModel dx="1400" dy="900" grid="1" gridSize="10" guides="1" tooltips="1" '
               'connect="1" arrows="1" fold="1" page="1" pageScale="1" pageWidth="1654" pageHeight="1169" '
               'math="0" shadow="0">')
    out.append('      <root>')
    out.append('        <mxCell id="0" /><mxCell id="1" parent="0" />')
    ids = {}
    for i, (t, (px, py, w, h, rws)) in enumerate(placed.items(), 1):
        tid = f'tb{i}'
        ids[t] = tid
        if physical:
            # Trang den nhu so do khai niem; giu nguyen ten bang that vi day la hop dong schema.
            style = (f'swimlane;horizontal=1;startSize={HEAD_H};'
                     f'resizeParent=0;resizeParentMax=0;resizeLast=0;collapsible=0;marginBottom=0;html=1;'
                     f'fontStyle=1;fontSize=13;align=center;fillColor=none;strokeColor=#000000;'
                     f'fontColor=#000000;swimlaneFillColor=none;swimlaneLine=1;')
            label = t
        else:
            # Conceptual: trang den, hop don, ten thuc the UPPER_SNAKE nhu ban ve cu.
            style = ('rounded=0;whiteSpace=wrap;html=1;fillColor=none;strokeColor=#000000;'
                     'fontColor=#000000;fontSize=11;fontFamily=Helvetica;align=center;verticalAlign=middle;')
            label = entity_name(t)
        out.append(f'        <mxCell id="{tid}" value="{esc(label)}" style="{style}" vertex="1" parent="1">')
        out.append(f'          <mxGeometry x="{px}" y="{py}" width="{w}" height="{h}" as="geometry" />')
        out.append('        </mxCell>')
        if rws:
            out += grid_cells(tid, rws, w)
    seen, k = set(), 0
    for r in rels:
        ct, pt = tbl[r['child']], tbl[r['parent']]
        if ct not in ids or pt not in ids:
            continue
        lbl = r['nav'] or '+'.join(r['cols'])
        if (ct, pt, lbl) in seen:
            continue
        seen.add((ct, pt, lbl)); k += 1
        # IE: dau cha = toi da 1 (bat buoc -> 2 vach, FK null -> vong tron); dau con = 0..n, hoac 0..1 neu 1:1.
        start = 'ERmandOne' if r['required'] else 'ERzeroToOne'
        end = 'ERzeroToMany' if r['many'] else 'ERzeroToOne'
        if physical:
            es = (f'edgeStyle=orthogonalEdgeStyle;rounded=0;html=1;jettySize=12;'
                  f'exitX=0.5;exitY=0;exitDx=0;exitDy=0;entryX=0.5;entryY=1;entryDx=0;entryDy=0;'
                  f'startArrow={start};startFill=0;endArrow={end};endFill=0;'
                  f'strokeColor=#000000;fontColor=#000000;fontSize=9;labelBackgroundColor=#ffffff;'
                  + ('dashed=1;' if gof[ct] != gof[pt] else ''))
        else:
            lbl = edge_label(r['nav'], r['cols'])
            es = (f'edgeStyle=orthogonalEdgeStyle;rounded=0;html=1;jettySize=12;'
                  f'exitX=0.5;exitY=0;exitDx=0;exitDy=0;entryX=0.5;entryY=1;entryDx=0;entryDy=0;'
                  f'startArrow={start};startFill=0;endArrow={end};endFill=0;'
                  f'strokeColor=#000000;fontColor=#000000;fontSize=9;labelBackgroundColor=#ffffff;')
        out.append(f'        <mxCell id="e{k}" value="{esc(lbl)}" style="{es}" edge="1" parent="1" '
                   f'source="{ids[pt]}" target="{ids[ct]}">')
        out.append('          <mxGeometry relative="1" as="geometry" />')
        out.append('        </mxCell>')
    if not physical:
        for a, b, j in bridged_many_to_many(set(ids)):
            k += 1
            start, end = NN_CARDINALITY.get(j, ('ERzeroToMany', 'ERzeroToMany'))
            es = ('edgeStyle=orthogonalEdgeStyle;rounded=0;html=1;jettySize=12;'
                  'exitX=0.5;exitY=0;exitDx=0;exitDy=0;entryX=0.5;entryY=1;entryDx=0;entryDy=0;'
                  f'startArrow={start};startFill=0;endArrow={end};endFill=0;'
                  'strokeColor=#000000;fontColor=#000000;fontSize=9;labelBackgroundColor=#ffffff;')
            out.append(f'        <mxCell id="e{k}" value="{esc(edge_label(None, [j]))}" style="{es}" '
                       f'edge="1" parent="1" source="{ids[a]}" target="{ids[b]}">')
            out.append('          <mxGeometry relative="1" as="geometry" />')
            out.append('        </mxCell>')
    out.append('      </root></mxGraphModel>')
    out.append('  </diagram>')
    out.append('</mxfile>')
    Path(path).open('w', encoding='utf-8').write('\n'.join(out))
    return len(placed), k



tbl = {c: e['table'] for c, e in ents.items()}
clr_of = {e['table']: c for c, e in ents.items()}
gof = {t: g for g, ts in GROUPS.items() for t in ts}

missing = sorted(set(tbl.values()) - set(gof))
if missing:
    raise SystemExit('Bang moi chua xep nhom, them vao GROUPS roi chay lai: ' + ', '.join(missing))

fk_cols = {}
for r in rels:
    for c in r['cols']:
        fk_cols.setdefault(tbl[r['child']], {}).setdefault(c, set()).add(tbl[r['parent']])

# ---------- Mermaid (.mmd tung nhom + ERD_v3_FULL.md) ----------
MMD_DIR = OUT_DIR / 'erd_v3'
MMD_FILES = ['01_identity', '02_assets_grid', '03_uav_fleet', '04_projects_premission',
             '05_missions', '06_ai_inspection', '07_maintenance', '08_reports_system']
FULL_MD = REPO / 'docs/database/ERD_v3_FULL.md'


def mmd_type(ty):
    return re.sub(r'[^A-Za-z0-9]+', '_', ty).strip('_')


def mmd_label(r):
    return r['nav'] or '+'.join(r['cols'])


def mmd_rel(r):
    parent_end = '||' if r['required'] else '|o'
    child_end = 'o{' if r['many'] else 'o|'
    return f'    {tbl[r["parent"]]} {parent_end}--{child_end} {tbl[r["child"]]} : "{mmd_label(r)}"'


def mmd_columns(t):
    """PK truoc (theo thu tu khoa), roi cac cot con lai; 6 cot audit gop 1 dong."""
    e = ents[clr_of[t]]
    uniq = {c for u in e['uniques'] if len(u) == 1 for c in u}
    names = e['pk'] + [n for n in e['props'] if n not in e['pk'] and n not in AUDIT]
    out = []
    for n in names:
        p = e['props'][n]
        fk = fk_cols.get(t, {}).get(n)
        mark = 'PK' if n in e['pk'] else ('FK' if fk else ('UK' if n in uniq else ''))
        notes = (['null'] if p['null'] else []) + (['-> ' + '/'.join(sorted(fk))] if fk else [])
        line = f'        {mmd_type(p["type"])} {n}' + (f' {mark}' if mark else '')
        out.append(line + (f' "{" ".join(notes)}"' if notes else ''))
    if any(a in e['props'] for a in AUDIT):
        out.append('        audit_6cols AUDIT "CreatedAt/By UpdatedAt/By IsDeleted DeletedAt"')
    return out


def mmd_group(tables):
    lines = ['erDiagram']
    for t in tables:
        lines += [f'    {t} {{'] + mmd_columns(t) + ['    }']
    lines.append('')
    lines += [mmd_rel(r) for r in rels if tbl[r['child']] in tables and tbl[r['parent']] in tables]
    return '\n'.join(lines) + '\n'


def mmd_conceptual():
    lines = ['erDiagram']
    for g, ts in GROUPS.items():
        lines.append(f'    %% ---- {g} ----')
        for t in ts:
            lines += [f'    {t} {{', '    }']
    lines.append('')
    lines += [mmd_rel(r) for r in rels]
    return '\n'.join(lines) + '\n'


def write_mermaid():
    MMD_DIR.mkdir(parents=True, exist_ok=True)
    concept = mmd_conceptual()
    (MMD_DIR / '00_conceptual.mmd').write_text(concept, encoding='utf-8')
    groups = []
    for (g, ts), name in zip(GROUPS.items(), MMD_FILES):
        body = mmd_group(ts)
        (MMD_DIR / f'{name}.mmd').write_text(body, encoding='utf-8')
        groups.append((g, name, body))
    write_full_md(concept, groups)


def write_full_md(concept, groups):
    n_tab = len(tbl)
    n_col = sum(len(ents[clr_of[t]]['props']) for t in tbl.values())
    def img(name):
        return f'*Ảnh: [`docs/diagrams/erd_v3/{name}.svg`](../diagrams/erd_v3/{name}.svg) — nguồn `.mmd` cùng thư mục.*'
    md = [
        '# ERD v3 — Conceptual + Physical (full)', '',
        'Sinh từ `ApplicationDbContextModelSnapshot.cs` (EF Core 9.0.16, OperationsService) —',
        'tức là **schema đang sống**, không phải bản vẽ tay. Mọi service map cùng một PostgreSQL;',
        'chỉ OperationsService sở hữu migration (`C-03`).', '',
        f'**{n_tab} bảng · {n_col} cột · {len(rels)} khoá ngoại.**',
        '6 cột audit (`CreatedAt/CreatedBy/UpdatedAt/UpdatedBy/IsDeleted/DeletedAt`) gộp thành 1 dòng `audit_6cols` cho đỡ rối.', '',
        'Các bảng **không** có trong sơ đồ vì đã DROP: `DroneHandovers` (`C-03`), `DroneTelemetry` (telemetry chi o RAM, `C-04`),',
        '`InspectionProjectTowers`, `MissionSpans`, `AssetComponents`, `Substations`, `ManagementUnits`, `LineSegments`,',
        '`EmergencyAlerts`, `AlertEscalations`, `InspectionSchedules`, `MaterialLogs`.', '',
        'Không có bảng tiến độ theo từng cột: tiến độ tính theo nhiệm vụ, và không có nhiệm vụ bay bù.', '',
        '## 1. Conceptual ERD', '',
        'Mỗi sơ đồ đã render sẵn SVG trong `docs/diagrams/erd_v3/` để dán vào báo cáo.', '', '',
        'Chỉ thực thể + quan hệ, không có cột. Chi tiết cột xem mục 2.', '',
        '```mermaid', concept.rstrip('\n'), '```', '', img('00_conceptual'), '',
        '## 2. Physical ERD theo nhóm', '',
        '`PK` khoá chính · `FK` khoá ngoại (chú thích `-> Bảng` là bảng đích) · `UK` unique 1 cột · `null` = cho phép rỗng.',
        f'Quan hệ liên nhóm bị cắt khỏi sơ đồ nhóm, nên mục 3 liệt kê đầy đủ cả {len(rels)} khoá ngoại.', '',
    ]
    for i, (g, name, body) in enumerate(groups, 1):
        md += [f'### 2.{i} {g}', '', '```mermaid', body.rstrip('\n'), '```', '', img(name), '']
    md += ['## 3. Toàn bộ khoá ngoại', '',
           '| Bảng con | Cột FK | Bảng cha | Null | OnDelete | Phạm vi |',
           '| :-- | :-- | :-- | :-- | :-- | :-- |']
    rows = sorted(rels, key=lambda r: (tbl[r['child']], '+'.join(r['cols'])))
    for r in rows:
        child, parent = tbl[r['child']], tbl[r['parent']]
        scope = 'trong nhóm' if gof[child] == gof[parent] else 'liên nhóm'
        null = 'NOT NULL' if r['required'] else 'NULL'
        md.append(f'| `{child}` | `{"+".join(r["cols"])}` | `{parent}` | {null} | {r["ondelete"]} | {scope} |')
    FULL_MD.write_text('\n'.join(md) + '\n', encoding='utf-8')


write_mermaid()
a = build(False, OUT_DIR / 'ERD_Conceptual_v3.drawio', 'ERD v3 - Conceptual')
b = build(True,  OUT_DIR / 'ERD_Physical_v3.drawio',  'ERD v3 - Physical (full)')
print('conceptual: %d bang, %d quan he' % a)
print('physical  : %d bang, %d quan he' % b)
