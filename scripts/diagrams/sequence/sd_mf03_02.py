"""Sinh SD-MF03-02: Field Media Upload tich hop MF04 (draw.io), theo dung luong code hien tai."""
import html, sys

OUT = sys.argv[1]
GAP, X0, TOP, HEAD, STEP = 150, 70, 60, 46, 34

P = [  # (ten, la actor)
    ('Inspector', True),
    ('Web UI\n(Mission Detail)', False),
    (':InspectionController\n(Operations)', False),
    (':UploadInspectionImage\nCommandHandler', False),
    (':MinIO', False),
    (':PostgreSQL', False),
    (':RabbitMQ', False),
    (':InspectionMediaUploaded\nConsumer (AI)', False),
    (':DirectAiAnalysisWorker\n(AI)', False),
    (':Modal YOLO\n(GPU)', False),
    (':NotificationService\n(SignalR)', False),
]
I, UI, CTL, H, MINIO, DB, MQ, CON, WRK, MODAL, NOTI = range(len(P))

cells, y, n, frames = [], TOP + HEAD + 30, [0], []


def cx(i):
    return X0 + i * GAP


def nid(p):
    n[0] += 1
    return f'{p}{n[0]}'


def esc(s):
    return html.escape(s, quote=True).replace('\n', '&lt;br&gt;')


SYNC = 'html=1;verticalAlign=bottom;endArrow=block;endFill=1;fontStyle=1;fontSize=11;labelBackgroundColor=none;'
REPLY = 'html=1;verticalAlign=bottom;endArrow=open;dashed=1;fontStyle=1;fontSize=11;labelBackgroundColor=none;'
ASYNC = 'html=1;verticalAlign=bottom;endArrow=open;endFill=0;fontStyle=1;fontSize=11;labelBackgroundColor=none;'
SELF = 'html=1;verticalAlign=bottom;endArrow=block;endFill=1;fontStyle=1;fontSize=11;align=left;labelBackgroundColor=none;rounded=0;'


def msg(a, b, label, kind='sync'):
    global y
    y += 13 * label.count('\n')  # nhan nhieu dong can cho phia tren
    style = {'sync': SYNC, 'reply': REPLY, 'async': ASYNC}[kind]
    cells.append(f'<mxCell id="{nid("m")}" value="{esc(label)}" style="{style}" edge="1" parent="1">'
                 f'<mxGeometry relative="1" as="geometry"><mxPoint x="{cx(a)}" y="{y}" as="sourcePoint"/>'
                 f'<mxPoint x="{cx(b)}" y="{y}" as="targetPoint"/></mxGeometry></mxCell>')
    y += STEP


def self_msg(a, label):
    global y
    x = cx(a)
    cells.append(f'<mxCell id="{nid("s")}" value="{esc(label)}" style="{SELF}" edge="1" parent="1">'
                 f'<mxGeometry relative="1" as="geometry"><mxPoint x="{x}" y="{y}" as="sourcePoint"/>'
                 f'<mxPoint x="{x}" y="{y + 16}" as="targetPoint"/>'
                 f'<Array as="points"><mxPoint x="{x + 30}" y="{y}"/><mxPoint x="{x + 30}" y="{y + 16}"/></Array>'
                 f'</mxGeometry></mxCell>')
    y += STEP + 10


def edges(a, b, depth):
    """Khung long nhau thut vao 12px moi cap de khong trung vien."""
    return cx(a) - 60 + 12 * depth, cx(b) + 70 - 12 * depth


def frame_open(kind, guard, a, b):
    global y
    frames.append((kind, guard, a, b, y - 22))
    y += 24


def frame_else(guard):
    """Duong chia cua alt + nhan nhanh con lai."""
    global y
    kind, g, a, b, y0 = frames[-1]
    x0, x1 = edges(a, b, len(frames) - 1)
    y += 6
    cells.append(f'<mxCell id="{nid("d")}" value="" style="html=1;dashed=1;endArrow=none;strokeColor=#000000;" '
                 f'edge="1" parent="1"><mxGeometry relative="1" as="geometry"><mxPoint x="{x0}" y="{y - 14}" as="sourcePoint"/>'
                 f'<mxPoint x="{x1}" y="{y - 14}" as="targetPoint"/></mxGeometry></mxCell>')
    cells.append(f'<mxCell id="{nid("g")}" value="{esc(guard)}" style="text;html=1;fontSize=10;fontStyle=2;align=left;" '
                 f'vertex="1" parent="1"><mxGeometry x="{x0 + 4}" y="{y - 12}" width="260" height="16" as="geometry"/></mxCell>')
    y += 30


def frame_close():
    global y
    kind, guard, a, b, y0 = frames.pop()
    x0, x1 = edges(a, b, len(frames))
    cells.append(f'<mxCell id="{nid("f")}" value="{kind}" style="shape=umlFrame;whiteSpace=wrap;html=1;width=46;height=20;'
                 f'fontSize=11;fillColor=none;" vertex="1" parent="1">'
                 f'<mxGeometry x="{x0}" y="{y0}" width="{x1 - x0}" height="{y - y0}" as="geometry"/></mxCell>')
    cells.append(f'<mxCell id="{nid("g")}" value="{esc(guard)}" style="text;html=1;fontSize=10;fontStyle=2;align=left;" '
                 f'vertex="1" parent="1"><mxGeometry x="{x0 + 50}" y="{y0 + 2}" width="300" height="16" as="geometry"/></mxCell>')
    y += 16


def note(a, b, text, h=34):
    global y
    cells.append(f'<mxCell id="{nid("n")}" value="{esc(text)}" style="shape=note;whiteSpace=wrap;html=1;size=10;fontSize=10;'
                 f'align=left;spacingLeft=4;verticalAlign=top;" vertex="1" parent="1">'
                 f'<mxGeometry x="{cx(a) - 50}" y="{y - 14}" width="{cx(b) - cx(a) + 100}" height="{h}" as="geometry"/></mxCell>')
    y += h + 6


# ---------------- Phan 1: upload dong bo (MF03) ----------------
msg(I, UI, 'Select photo/video and press Upload')
msg(UI, CTL, 'POST /api/v1/inspections/upload\n(multipart: missionId, capturedAt, lat?, lng?, file)')
msg(CTL, H, 'Send(UploadInspectionImageCommand)')
msg(H, DB, 'load Mission, active MissionAssignment, UserGeographicScope')
msg(DB, H, 'mission, assignments, scopes', 'reply')
frame_open('alt', '[not yet flying / cancelled / not assigned / already Completed]', UI, DB)
msg(H, CTL, 'throw BusinessRule / Forbidden', 'reply')
msg(CTL, UI, '403 FORBIDDEN / 409 MISSION_NOT_EXECUTING_OR_COMPLETED,\nMISSION_CANCELLED, MISSION_ORIGINAL_MEDIA_CLOSED', 'reply')
frame_close()
self_msg(H, 'ComputeSha256(file)')
msg(H, DB, 'find InspectionMedia (missionId, checksum)')
msg(DB, H, 'existing media / null', 'reply')
frame_open('alt', '[same file already uploaded to this mission]', UI, DB)
msg(H, CTL, 'existing media (isDuplicate = true)', 'reply')
msg(CTL, UI, '200 OK (existing mediaId)', 'reply')
frame_close()
self_msg(H, 'ExifMetadataExtractor: EXIF GPS wins over device lat/lng')
msg(H, DB, 'mission MissionTargets + Tower.Geom')
msg(DB, H, 'target towers', 'reply')
self_msg(H, 'NearestMissionTowerId (Haversine); no GPS → null')
msg(H, MINIO, 'SaveImageAsync(file)')
msg(MINIO, H, 'objectKey', 'reply')
self_msg(H, 'extract metadata; DJI video: GPS track from subtitles')
msg(H, DB, 'one transaction: INSERT InspectionMedia (AiQueued, ReviewPending)\n+ OutboxMessage(InspectionMediaUploadedEvent)')
msg(DB, H, 'saved', 'reply')
msg(H, NOTI, 'MEDIA_UPLOADED (realtime, non-blocking)', 'async')
msg(H, CTL, 'UploadInspectionImageResult (signed fileUrl)', 'reply')
msg(CTL, UI, '200 OK (mediaId, fileUrl, checksum)', 'reply')
msg(UI, I, 'Show media as "Waiting for AI"', 'reply')

# ---------------- Phan 2: bat dong bo sang MF04 ----------------
y += 10
note(H, MODAL, 'MF04 (asynchronous): the inspector does not wait; when AI finishes, analysts are notified in realtime to review defects.', 22)
msg(DB, MQ, 'OutboxDispatcher publishes inspection.media.uploaded', 'async')
msg(MQ, CON, 'deliver InspectionMediaUploadedEvent', 'async')
msg(CON, DB, 'StartUploadedMediaAnalysis: verify event matches media;\nINSERT AIAnalysisRun (Queued), idempotent by EventId')
msg(DB, CON, 'runId', 'reply')
msg(CON, MQ, 'ack (on error: nack → dead-letter)', 'async')
frame_open('loop', '[every 2 s, holding the GPU advisory lock]', DB, MODAL)
msg(WRK, DB, 'take oldest Queued run → Processing (media AiProcessing)')
msg(WRK, MINIO, 'download original media')
msg(MINIO, WRK, 'file', 'reply')
self_msg(WRK, 'ffmpeg: photo = 1 frame, video ≤ 120 frames')
msg(WRK, MODAL, 'detect(frames)')
msg(MODAL, WRK, 'detections (label, bbox, confidence)', 'reply')
frame_open('alt', '[success]', DB, MODAL)
msg(WRK, DB, 'map label → DefectCategory; INSERT DetectedAnomaly (InReview),\nlink tower by frame GPS; media AiCompleted; run Completed\n+ Outbox AiDetectionCompleted, AIAnalysisStatusChanged')
frame_else('[timeout / inference error / category not configured]')
msg(WRK, DB, 'run Failed (AI_TIMEOUT, ...); media AiFailed\n+ Outbox AIAnalysisStatusChanged')
frame_close()
frame_close()
msg(DB, MQ, 'OutboxDispatcher publishes AI result events', 'async')
msg(MQ, NOTI, 'AiDetectionCompleted / AIAnalysisStatusChanged', 'async')
msg(NOTI, UI, 'SignalR /hubs/notifications: AI status, new defects to review', 'async')
msg(UI, I, 'Update media AI status', 'reply')

# ---------------- Lifeline + khung ----------------
H_ALL = y + 30
life = []
for i, (name, actor) in enumerate(P):
    if actor:
        st = ('shape=umlLifeline;participant=umlActor;perimeter=lifelinePerimeter;whiteSpace=wrap;html=1;container=0;'
              'collapsible=0;recursiveResize=0;verticalAlign=bottom;labelPosition=center;verticalLabelPosition=top;'
              'align=center;size=40;fontSize=11;')
    else:
        st = ('shape=umlLifeline;perimeter=lifelinePerimeter;whiteSpace=wrap;html=1;container=0;collapsible=0;'
              'recursiveResize=0;outlineConnect=0;size=46;fontSize=10;')
    w = 20 if actor else 136
    life.append(f'<mxCell id="L{i}" value="{esc(name)}" style="{st}" vertex="1" parent="1">'
                f'<mxGeometry x="{cx(i) - w / 2}" y="{TOP}" width="{w}" height="{H_ALL - TOP}" as="geometry"/></mxCell>')
W = cx(len(P) - 1) + 100
title = (f'<mxCell id="title" value="SD-MF03-02 – Field Media Upload&lt;br&gt;Integration with MF04" '
         f'style="shape=umlFrame;whiteSpace=wrap;html=1;width=230;height=40;fontSize=11;fontStyle=1;" vertex="1" parent="1">'
         f'<mxGeometry x="0" y="0" width="{W}" height="{H_ALL + 20}" as="geometry"/></mxCell>')
xml = ('<mxfile host="app.diagrams.net"><diagram id="sd-mf03-02" name="SD-MF03-02">'
       f'<mxGraphModel dx="1000" dy="1000" grid="1" gridSize="10" guides="1" tooltips="1" connect="1" arrows="1" '
       f'fold="1" page="1" pageScale="1" pageWidth="{W + 20}" pageHeight="{H_ALL + 40}" math="0" shadow="0"><root>'
       '<mxCell id="0"/><mxCell id="1" parent="0"/>' + title + ''.join(life) + ''.join(cells) +
       '</root></mxGraphModel></diagram></mxfile>')
open(OUT, 'w', encoding='utf-8').write(xml)
print(OUT, 'height', H_ALL)
