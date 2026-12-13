"""Sinh SD-MF04-01: AI Media Analysis + Local Threshold Evaluation (draw.io), theo dung luong code hien tai."""
import html, sys

OUT = sys.argv[1]
GAP, X0, TOP, HEAD, STEP = 150, 70, 60, 46, 34

P = [  # (ten, la actor)
    (':RabbitMQ', False),
    (':InspectionMediaUploaded\nConsumer', False),
    (':StartUploadedMedia\nAnalysisCommandHandler', False),
    (':DirectAiAnalysisWorker', False),
    (':DirectAiAnalysis', False),
    (':MinIO', False),
    (':Modal GPU\n(YOLO detector)', False),
    (':ProcessAiAnalysis\nResultCommandHandler', False),
    (':LocalInspection\nEvaluationClient', False),
    (':PostgreSQL', False),
]
MQ, CON, START, WRK, ANA, MINIO, MODAL, PROC, EVAL, DB = range(len(P))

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
    y += 13 * label.count('\n')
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


note(MQ, START, '1 – Queue the analysis job (event from media upload, SD-MF03-02)', 22)
msg(MQ, CON, 'InspectionMediaUploadedEvent (AMQP)', 'async')
msg(CON, START, 'Send(StartUploadedMediaAnalysisCommand)')
msg(START, DB, 'load InspectionMedia; check it matches the event\n(mission, tower, uploader)')
msg(DB, START, 'media', 'reply')
frame_open('alt', '[a run for this EventId or an active run for this media exists]', CON, DB)
msg(START, CON, 'existing runId (idempotent)', 'reply')
frame_else('[new]')
msg(START, DB, 'INSERT AIAnalysisRun (Queued, Cloud)')
msg(START, CON, 'runId', 'reply')
frame_close()
msg(CON, MQ, 'BasicAck (error → BasicNack → dead-letter)', 'async')

y += 10
note(WRK, PROC, '2 – Worker claims the GPU slot and runs inference on Modal', 22)
frame_open('loop', '[every 2 s]', WRK, DB)
msg(WRK, DB, 'pg_try_advisory_lock(GPU slot)')
msg(DB, WRK, 'slot owned', 'reply')
frame_open('alt', '[a Processing run is left over from a crashed worker]', WRK, DB)
msg(WRK, PROC, 'Send(Failed, AI_RUN_INTERRUPTED); end this round')
frame_close()
msg(WRK, DB, 'oldest Queued run (UAV-flight media)')
msg(DB, WRK, 'run', 'reply')
msg(WRK, PROC, 'Send(status = Processing)')
msg(PROC, DB, 'run Processing, media AiProcessing')
msg(WRK, DB, 'read Ai:RunTimeoutMinutes (SystemSettings, max 30 min)')
msg(WRK, ANA, 'AnalyzeAsync(run) with deadline')
msg(ANA, MINIO, 'download original media')
msg(MINIO, ANA, 'file', 'reply')
self_msg(ANA, 'ffprobe + ffmpeg: photo = 1 frame, video ≤ 120 sampled frames')
frame_open('loop', '[each frame]', ANA, MODAL)
msg(ANA, MODAL, 'DetectAsync(frame)  (transient error: retry ≤ 2, backoff)')
msg(MODAL, ANA, 'boxes (class, bbox, confidence), model', 'reply')
self_msg(ANA, 'keep known defect classes, normalise bbox, merge tracks')
frame_close()
frame_open('opt', '[video]', ANA, MINIO)
msg(ANA, MINIO, 'SaveFrameAsync(frames with detections)')
msg(MINIO, ANA, 'frame URLs', 'reply')
frame_close()
msg(ANA, WRK, 'result (Completed) / Failed (AI_TIMEOUT, inference code)', 'reply')
msg(WRK, DB, 'map model labels → DefectCategory (AiLabel:* settings)')
msg(DB, WRK, 'mapped / AI_DEFECT_CATEGORY_NOT_CONFIGURED', 'reply')
msg(WRK, PROC, 'Send(ProcessAiAnalysisResultCommand)')

y += 10
note(PROC, DB, '3 – Store detections and evaluate locally', 22)
frame_open('alt', '[Completed]', PROC, DB)
msg(PROC, DB, 'prior unsuperseded detections of this media, label map')
msg(DB, PROC, 'priors, labels', 'reply')
frame_open('loop', '[each detection]', PROC, DB)
self_msg(PROC, 'label → category (NONE = skip); location: detection GPS\n→ video GPS track at frame time → photo capture point')
msg(PROC, DB, 'nearest mission target tower (if media has none)')
frame_open('alt', '[same defect already reviewed (IoU ≥ 0.5)]', PROC, DB)
self_msg(PROC, 'skip: keep reviewed record, no second event')
frame_else('[new or awaiting review]')
msg(PROC, DB, 'add DetectedAnomaly (InReview); supersede older awaiting-review matches')
frame_open('opt', '[category is not OTHER]', PROC, EVAL)
msg(PROC, EVAL, 'EvaluateAsync(category, confidence)')
self_msg(EVAL, 'score from confidence +\ncategory weight; SystemSettings\nthresholds → severity, risk')
msg(EVAL, PROC, 'severity, risk level, priority score → AnalystNotes', 'reply')
frame_close()
msg(PROC, DB, 'Outbox AiDetectionCompletedEvent')
frame_close()
frame_close()
msg(PROC, DB, 'media AiCompleted; run Completed (model name)')
frame_else('[Failed]')
msg(PROC, DB, 'media AiFailed; run Failed ([error code] message)')
frame_close()
msg(PROC, DB, 'Outbox AIAnalysisStatusChangedEvent (to requester); SaveChanges')
msg(DB, PROC, 'saved', 'reply')
frame_close()
msg(DB, MQ, 'OutboxDispatcher publishes events → NotificationService (SignalR)', 'async')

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
title = (f'<mxCell id="title" value="SD-MF04-01 – AI Media Analysis and&lt;br&gt;Local Threshold Evaluation" '
         f'style="shape=umlFrame;whiteSpace=wrap;html=1;width=240;height=40;fontSize=11;fontStyle=1;" vertex="1" parent="1">'
         f'<mxGeometry x="0" y="0" width="{W}" height="{H_ALL + 20}" as="geometry"/></mxCell>')
xml = ('<mxfile host="app.diagrams.net"><diagram id="sd-mf04-01" name="SD-MF04-01">'
       f'<mxGraphModel dx="1000" dy="1000" grid="1" gridSize="10" guides="1" tooltips="1" connect="1" arrows="1" '
       f'fold="1" page="1" pageScale="1" pageWidth="{W + 20}" pageHeight="{H_ALL + 40}" math="0" shadow="0"><root>'
       '<mxCell id="0"/><mxCell id="1" parent="0"/>' + title + ''.join(life) + ''.join(cells) +
       '</root></mxGraphModel></diagram></mxfile>')
open(OUT, 'w', encoding='utf-8').write(xml)
print(OUT, 'height', H_ALL)
