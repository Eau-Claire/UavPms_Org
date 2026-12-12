# Report 5 — MF04 AI testing additions (draft, 22/11/2026)

Text to paste into Report 5. Each block names the place it replaces or extends. Numbers come from
`uavpms-server/modal/perf/results/2026-11-22_1424/` (official MF04 AI run, commit e6c9408) and
`.../2026-11-22_retest/retest_defects.json` and `.../mf04_e2e/2026-11-22_12xx_*/summary.json`
(end-to-end runs on the VPS stack, 22/11/2026).

---

## A. Record of Changes — new row

| Date | A* M, D | In charge | Change Description |
|---|---|---|---|
| 22/11/2026 | M | SE193418 - Phạm Hoàng Minh Châu | Added Section III (MF04 AI service testing): deployed architecture (Modal T4 + RabbitMQ bridge), AI SLA, AI-PERF/ROB/OUT results, end-to-end tests on the VPS stack, 22 Python unit tests, model accuracy and train/test leakage impact, DEF-009..016, backend flow tests after AI detection, cold-start limitation. |

## B. Section 1 — corrections

**§1 intro, replace "a Python FastAPI + YOLO26m Vision Inference Service communicating over HTTP REST" with:**

> a YOLO26m inference service deployed on Modal serverless GPU (NVIDIA Tesla T4, model `seed85_curated_yolo26m`), reached through a Python RabbitMQ bridge (`ai-bridge`) that consumes `ai.analysis.server.image.requested` and publishes results to `ai.analysis.result`

**Table 1, MF04 row, Target Components:**

> Angular 21 Portal, AIInspectionService, InspectionEvaluationService (gRPC), ai-bridge (RabbitMQ consumer), YOLO26m detector on Modal (T4 GPU), OperationsService, RabbitMQ

**Table 1, MF04.2 sub-function:** "YOLO26m Vision REST Detection" → "YOLO26m detection via RabbitMQ bridge and Modal GPU endpoint, InspectionEvaluationService gRPC severity scoring".

**§1.2, replace the two performance bullets with:**

> - Standard REST API CRUD and query endpoints respond within 1,000 ms (p95) under normal load. *(§1.2 currently says 500 ms and §2.1.4 says 1,000 ms; keep one value.)*
> - AI service (MF04), measured on Modal Tesla T4, input 640×640 letterbox, model `seed85_curated_yolo26m`, dataset `finding_nemo_human_reviewed_6cls`:
>   - AI-SLA-1: server-side AI processing (decode → preprocess → inference → NMS → post-processing) p95 < 3.0 s per image.
>   - AI-SLA-2: client round-trip per image, warm service, mean ≤ 5.0 s.
>   - AI-SLA-3: asynchronous end-to-end time (upload accepted → AIAnalysisRun Completed) is recorded per run; proposed target p95 ≤ 30 s for a batch of up to 50 images. *(Team to confirm; measured 21.2 s for 50 concurrent uploads after the bridge change, Section III.7.)*
>   - Cold start is excluded from AI-SLA-2 and reported as a limitation (Section III.6).

## C. Section 2 — corrections

**§2.1.4 Technique, replace "benchmark_ai.py / k6 scripts" with:**

> `modal/perf/mf04_ai_tests.py` (AI service latency, load, soak, robustness and output checks against the deployed Modal endpoint), `uavpms-server/modal/perf/mf04_e2e.py` (end-to-end upload → bridge → Modal → database → Analyst, including bridge restart and outage), and k6 for REST endpoints.

**§2.1.4 Completion Criteria, AI sentence:** replace "AI inference should target an average processing time of 5 seconds or less per image" with "AI processing meets AI-SLA-1 and AI-SLA-2 (§1.2); cold start is reported separately."

**Table 4, add rows:**

| Purpose | Tool | Vendor/In-house | Version |
|---|---|---|---|
| AI service unit tests | Python unittest (`modal/tests`, `bridge/tests`) | In-house | Python 3.11 |
| AI performance, robustness and accuracy runs | `mf04_ai_tests.py`, `leakage_impact.py`, `retest_defects.py`, Modal SDK | In-house / Modal | modal 1.5.5 |
| AI end-to-end and recovery | `uavpms-server/modal/perf/mf04_e2e.py` (httpx, psycopg, docker CLI) | In-house | — |
| Dataset leakage audit | SHA-256 + 64-bit dHash (`audit_split_leakage.py`) | In-house | — |

**Table 6, replace the "AI Vision Service Runtime" row:**

| Purpose | Tool / Component | Provider | Version |
|---|---|---|---|
| AI Vision Service Runtime | Modal serverless GPU (Tesla T4, 1 container max, scale-down 60 s) running Ultralytics YOLO26m `seed85_curated_yolo26m`; `ai-bridge` container on the VPS (RabbitMQ ↔ Modal) | Modal / Ultralytics | Ultralytics 8.4.172, Python 3.11 |

## D. Section 4.1 — add Python AI unit tests

| No | Module Code | Function / Service Under Test | Location | Cases | Result |
|---|---|---|---|---|---|
| 7 | MF04-AI-UT | Post-processing: per-class thresholds, same-class box merge, cross-class resolution, config loading | `modal/tests/test_postprocess.py` | 11 | 11/11 Passed |
| 8 | MF04-AI-UT | Image input validation: JPEG/PNG/MPO accepted, EXIF orientation, 413/415 rejections | `modal/tests/test_media.py` | 3 | 3/3 Passed |
| 9 | MF04-AI-UT | BE contract: pixel → normalized box, clipping, invalid boxes, stable detection id | `modal/tests/test_be_contract.py` | 4 | 4/4 Passed |
| 10 | MF04-AI-UT | Bridge: durable job store and replay, concurrent job selection, normalized boxes, large-frame downscale | `bridge/tests/test_contracts.py` | 4 | 4/4 Passed |

These are automated suites (22 tests, about 1 s). Count them separately from the 90 workbook UT cases.

---

## E. New Section III — MF04 AI Service Testing

### III.1 Scope and environment

Scope: the AI part of MF04, from image receipt to bounding boxes (III.2–III.5), plus the end-to-end path through the backend (III.7).

| Item | Value |
|---|---|
| Model | YOLO26m `seed85_curated_yolo26m`, checkpoint SHA-256 `8682baa0…`, 6 classes |
| Post-processing | per-class confidence thresholds tuned on val (insulator 0.35, insulator_broken 0.25, flashover 0.25, bird_nest 0.35, foreign_object 0.40, broken_strand 0.20); same-class box merge on |
| Runtime | Modal, Tesla T4, `max_containers=1`, `scaledown_window=60 s`, region us-east |
| Client | Vietnam → us-east via Modal SDK (≈ 550 ms network round-trip) |
| Dataset | `finding_nemo_human_reviewed_6cls` (Finding Nemo cross-labelled, human-accepted labels): val 2,271 images / 3,204 boxes, test 1,931 images / 2,850 boxes. These test labels differ from Finding Nemo V5 (same images, 2,769 boxes) |

### III.2 Performance and reliability results

| ID | Scenario | Result | Key measurement |
|---|---|---|---|
| AI-PERF-00 | Cold start | Measured (limitation) | 9.3–10.5 s first request after > 60 s idle (container start ≈ 3–4 s, model load 2.7 s, first predict 2.4 s) |
| AI-PERF-01 | 640×640, 30 requests | Passed | server p95 43 ms; round-trip mean 603 ms |
| AI-PERF-02 | 1920×1080, 20 requests | Passed | server p95 58 ms; round-trip mean 792 ms |
| AI-PERF-03 | 3840×2160, 20 requests | Passed | server p95 138 ms; round-trip mean 877 ms |
| AI-PERF-04 | 10 sequential images | Passed | round-trip mean 631 ms, 1.6 images/s |
| AI-PERF-05 | 50 concurrent images | Passed (at limit) | round-trip p95 4,979 ms vs 5,000 ms; 9.8 images/s |
| AI-PERF-06 | 100 consecutive images | Passed | 0 errors; RSS 5,084 → 5,105 MiB; VRAM 491 MiB constant |
| AI-PERF-07 | 30-minute soak | Passed | 2,933 requests, 0 errors; RSS +0.5 %; no container restart |
| AI-PERF-08 | Bridge restart with jobs queued | Passed | 20 jobs, bridge restarted mid-run (3 jobs in flight): 20/20 Completed exactly once, 0 lost, 0 duplicated (Section III.7) |
| AI-ROB-06 | Corrupt / wrong format / oversized input | Passed | rejected with 413/415; next valid request succeeds; PNG and DJI MPO accepted |
| AI-OUT-01 | Output validity | Passed | 7,815 responses, 0 invalid class, confidence or box |

### III.3 Robustness

| ID | Condition | Recall (val subset) | Note |
|---|---|---|---|
| AI-ROB-01 | Low light | 0.865 → 0.823 (−4.2 pts) | precision unchanged |
| AI-ROB-02 | Motion blur | 0.865 → 0.852 (−1.3 pts) | acceptable |
| AI-ROB-04 | Small objects | insulator_broken < 16 px: 0.18; broken_strand 16–32 px: 0.29, 32–64 px: 0.50 | main weakness |
| AI-ROB-05 | Defect-free background | 17/174 images (9.8 %) with a false box | — |
| AI-ROB-03 | Cluttered background | Not Executed | no labelled set |

### III.4 Detection accuracy of the deployed endpoint (IoU 0.5, after post-processing)

| Split | Precision | Recall | F1 | Macro-F1 |
|---|---|---|---|---|
| val | 0.891 | 0.841 | 0.865 | 0.824 |
| test | 0.892 | 0.821 | 0.855 | 0.796 |

Per-class F1 on test: insulator 0.906, insulator_broken 0.812, flashover 0.758, bird_nest 0.881, foreign_object 0.765, broken_strand 0.656.

Train/test leakage: 0 exact duplicates; 53 test images are near-duplicates of training images (dHash ≤ 4). Removing them changes the overall F1 from 0.855 to 0.853 and the foreign_object F1 from 0.765 to 0.719. The removed images contain about 19 of the 111 foreign_object instances and are detected almost perfectly, so this drop cannot be attributed to leakage alone; it is reported as a sensitivity analysis.

Model experiments V7.1/V7.2 (extra foreign_object data) did not pass the validation gate (mAP50-95 ≥ seed85 and foreign_object AP not lower); seed85 remains deployed.

### III.5 Defects found by AI testing (III.2–III.7)

| ID | Severity | Description | Fix | Retest |
|---|---|---|---|---|
| DEF-009 | High | DJI images (MPO container) rejected with 415; 6 test images failed | accept JPEG, MPO, PNG | Passed: 6/6 MPO test images accepted (22/11) |
| DEF-010 | High | 10 MiB / 20 MP limit rejected full-resolution UAV images (19–47 MB, 50 MP); 23 test images failed | limit 50 MiB / 60 MP, EXIF orientation applied | Passed: 23/23 images > 10 MiB or > 20 MP accepted (22/11) |
| DEF-011 | Medium | single-image predict used a rectangular letterbox unlike training/tuning; val recall 0.813 vs 0.840 offline | square letterbox (`rect=False`) | Passed: endpoint boxes = local square-letterbox predict on 40/40 landscape val images (rect letterbox would match only 19/40) (22/11) |
| DEF-012 | High | the ai-bridge rejected frames above 20 MP (`Frame too large`), so full-size UAV images failed on the real path even after DEF-010 | bridge downscales frames above 20 MP; boxes are normalized, so they stay valid for the original image | Passed: 2/2 images of 8688×5792 completed end to end (AI-E2E-05, 22/11) |
| DEF-013 | Medium | AI label mapping sent insulator_flashover, foreign_object and broken_strand to BROKEN_INSULATOR, so the Analyst could not tell these defects apart | three DefectCategories added and `AiLabel:*` updated (data only, severity weights unchanged) | Passed: 9/9 class images stored as FLASHOVER / FOREIGN_OBJECT / BROKEN_STRAND / BROKEN_INSULATOR (AI-E2E-04, 22/11) |
| DEF-014 | High | uploads above about 30 MB fail with HTTP 502: gateway allows 52 MB, OperationsService keeps the Kestrel default | backend: raise OperationsService `MaxRequestBodySize` to match the gateway, or reject with 413 and a clear message | **Open**: 27.4 / 28.7 / 29.0 MB accepted end to end; 34.2 / 48.8 MB → 502 with empty body (22/11, BE-1) |
| DEF-015 | Medium | confirming a detection through the AI-service routes (`PUT /anomalies/{id}/validate`, `PUT /missions/{m}/ai-analysis/detections/{id}/review`) makes the OperationsService consumer fail (`invalid input syntax for type json`, "Error processing AI detection"); the event is rejected without a dead-letter queue | backend: align the DefectDetectedEvent payload with what `operations.defect-record` expects, add a DLQ | **Open**: 3 errors at 13:33 on 22/11, one per AI-route confirmation; the ticket itself is still created (BE-2) |
| DEF-016 | Medium | reanalysis of a media keeps the previous cloud detections active and adds the new ones, so the Analyst queue and report counts contain duplicates | backend: supersede previous cloud detections of the same media (as already done for edge results) | **Open**: 1 → 2 active detections for the same defect (BE-4) |

**§5.4 update with these eight:** 16 defects in total: Critical 0; High 6 (DEF-002, 008, 009, 010, 012, 014; 37.5 %); Medium 9 (DEF-001, 003, 004, 005, 007, 011, 013, 015, 016; 56.3 %); Low 1 (DEF-006; 6.3 %). Resolution rate 13/16 (81.3 %); DEF-014, 015 and 016 are open and owned by the backend. Update Table 12's MF04 row to "10 (DEF-005, 006, 009–016)", and the Total row and §5.4 "100% Closed" wording accordingly.

### III.6 Limitations and operational risks

1. **Cold start ≈ 10 s.** The first image after more than 60 s without traffic exceeds AI-SLA-2. Analysis is asynchronous, so the user sees a delayed result, not an error. Mitigations, not applied: warm-up predict at container start (−2.4 s, no cost), or `min_containers=1` (removes cold start, T4 billed 24/7).
2. **Single GPU container.** In the first run Modal replaced the container and one request waited 258 s. The bridge retries (120 s timeout, 3 attempts), so the job was not lost but was delayed 4–5 min. A GPU fallback or `max_containers=2` raises cost; team decision.
3. **Concurrency headroom.** 50 concurrent images reach p95 4.98 s; heavier bursts need more containers or accept longer queue time.
4. Any checkpoint change requires re-tuning thresholds on val and re-running this section.

### III.7 End-to-end AI flow through the backend

Executed 22/11/2026 with `uavpms-server/modal/perf/mf04_e2e.py` on the VPS stack, mission MS-20261116084912426-942, 61 images from the test split (50 sampled, 9 chosen for flashover / foreign object / broken strand, 2 full-size 50 MP UAV images). Upload by the regression SystemAdmin account, review by the regression Analyst account. Path: `POST /api/v1/inspections/upload` → `AIAnalysisRuns` → RabbitMQ → ai-bridge → Modal T4 → `ai.analysis.result` → `DetectedAnomalies` + gRPC severity → Analyst API.

Every run checks:
- each run Completed exactly once;
- model = `seed85_curated_yolo26m` (not MockAI);
- every bounding box lies inside the image;
- every detection has a gRPC severity;
- the Analyst API returns every detection;
- no detection dropped for an unknown category.

Two rounds were run. Round 1 used the original bridge, which handles one job at a time. Round 2 ran after two changes made on the AI side:
- the bridge processes 3 jobs concurrently, keeps its HTTPS connection to Modal open, and downscales frames above 20 MP instead of rejecting them;
- the AI label mapping was split (finding 1).

| ID | Scenario | Images | Round 1 p50 / p95 | Round 2 p50 / p95 | Result | Notes |
|---|---|---|---|---|---|---|
| AI-E2E-00 | Preflight | — | — | — | Passed | MockAI disabled; exactly 1 consumer (bridge) on `ai.analysis.server.image.requested` |
| AI-E2E-01 | Upload → Analyst | 10 | 13.3 s / 22.1 s | 13.3 s / 15.1 s | Passed | first batch includes the ≈ 10 s Modal cold start; same-mission re-upload returns the existing media, no new run; Analyst review saved |
| AI-E2E-02 | Concurrent jobs (10 parallel uploads) | 50 | 49.7 s / 92.5 s | **12.5 s / 21.2 s** | Passed | upload API p95 263 ms; 0 lost or duplicated runs |
| AI-PERF-08 | Bridge restart mid-run | 20 | 23.4 s / 41.2 s | 7.4 s / 10.2 s | Passed | restart while 3 jobs were in flight; all completed exactly once |
| AI-E2E-03 | Bridge stopped ≈ 70 s, then started | 10 | 80.4 s / 89.3 s | 65.4 s / 67.2 s | Passed | jobs waited in RabbitMQ and completed after restart (time is dominated by the outage) |
| AI-E2E-04 | One image per defect class (flashover, foreign object, broken strand) | 9 | — | 7.2 s / 8.1 s | Passed | categories FLASHOVER, FOREIGN_OBJECT, BROKEN_STRAND stored and shown to the Analyst |
| AI-E2E-05 | UAV images 8688×5792 (50 MP, 2.8–19.4 MB) | 2 | — | 16.4 s / 18.8 s | Passed | downscaled by the bridge; before the change the bridge rejected frames > 20 MP |

Round 2 bridge log: 99 jobs processed, 99 results confirmed; 0 processing failures, publish retries or exhausted attempts. Result delivery from bridge to backend: 18 ms mean.

Findings and actions:
1. **AI label mapping merged defect classes (DEF-013, fixed, data only).** `SystemSettings` mapped `insulator_flashover`, `foreign_object` and `broken_strand` to `BROKEN_INSULATOR`, so the Analyst saw them as "broken insulator". Fix: three DefectCategories added: FLASHOVER, FOREIGN_OBJECT, BROKEN_STRAND. Each has weight 0.9 and is an emergency class, as before, so severity scoring is unchanged. The `AiLabel:*` settings now point to these categories. Script: `uavpms-server/bridge/sql/split_ai_defect_categories.sql` (transactional, idempotent, checks every mapping resolves). No backend code changed. Detections stored before the change keep BROKEN_INSULATOR.
2. **Sequential bridge limited batch latency (fixed).** Round 1 processed about 0.5 images/s, so 50 images reached p95 92.5 s. Round 2 runs 3 concurrent jobs (`WORKERS`, 1–8) and reaches p95 21.2 s, which meets the proposed AI-SLA-3 (p95 ≤ 30 s) for 50 images.
3. **Backend upload limit for full-size UAV images (DEF-014, open, backend).** Uploads of 32.6 MB and 46.5 MB fail with HTTP 502. The gateway allows 52 MB, but OperationsService keeps the Kestrel default (~30 MB) and closes the connection. UAV images up to that size pass end to end (AI-E2E-05). Raising OperationsService `MaxRequestBodySize` to match the gateway is a backend change; reported, not changed.

Test data written: 211 test images and their detections on mission MS-…-942; one detection marked Rejected.

### III.8 Backend flows after AI detection

Executed 22/11/2026 on the VPS stack with `uavpms-server/modal/perf/mf04_be_flows.py` (gateway API calls + database reads) and `mf04_db_checks.py` (stored data compared with the model output for the same images). Results: `modal/perf/results/mf04_e2e/2026-11-22_1330_def014`, `_1334_be_flows`, `_1415_gps`, `_db_checks`.

| ID | Test | Result | Evidence |
|---|---|---|---|
| BE-1 | Upload size limit (DEF-014) | **Failed** | 27.4, 28.7, 29.0 MB accepted and analysed; 34.2 and 48.8 MB → HTTP 502, empty body. Expected: accepted, or 413 with a clear message |
| BE-2 | Confirm → maintenance ticket, Analyst Review route (`PUT /anomalies/{id}/validate`) | Passed (with DEF-015) | 1 ticket; second Confirm → 400 `ANOMALY_NOT_IN_REVIEW`; OperationsService logs a consumer error |
| BE-2b | Confirm → ticket, AI review route (`PUT …/ai-analysis/detections/{id}/review`, Accepted) | Passed (with DEF-015) | 1 ticket; same consumer error |
| BE-2c | Confirm → ticket, Mission route (`POST /missions/{m}/detections/{id}/review`), sent twice | Passed | 1 ticket; second request → 400 `ANOMALY_NOT_IN_REVIEW` |
| BE-2d | Mission route, 5 identical requests at once | Passed | 1 × 200, 4 × 400; 1 ticket |
| BE-2e | Analyst Review route, 5 identical Confirm requests at once | Passed | 1 × 200, 4 × 400 |
| BE-3 | Label mapping on stored data (64 images, 92 model boxes) | Passed | each defect label stored once with its category: insulator_broken → BROKEN_INSULATOR, insulator_flashover → FLASHOVER, bird_nest → BIRD_NEST, foreign_object → FOREIGN_OBJECT, broken_strand → BROKEN_STRAND; 35 insulator boxes → 0 defects |
| BE-4 | Reanalysis of the same media | **Failed** (DEF-016) | new run created; second request while pending → 409 `DUPLICATE_REQUEST`; after completion 2 active detections instead of 1 |
| BE-5 | GPS | Passed | no EXIF GPS → `CaptureLocation` NULL (64/64, no tower fallback); EXIF 10.845678, 106.801234 → stored exactly (SRID 4326); detection `Location` NULL (worker sends none) |
| BE-5b | Bounding boxes | Passed | stored `{x, y, width, height}`, normalized 0–1, top-left origin, equal to the model box (IoU 1.0 on 57/57 matched detections, including 50 MP images downscaled by the bridge) |
| BE-6 | Defect report export | Passed (scope note) | report `defectCount` 204 = database count excluding Rejected; Excel 204 data rows + header; PDF valid; Rejected not listed. The count includes unreviewed (InReview) detections, not only Confirmed. Export formats are PDF and Excel; no CSV |
| BE-7 | Regression after DEF-014 fix | Not Executed | DEF-014 not fixed; rerun the III.7 suite and BE-1 after the backend change |

Notes for the SRS/SDD: the Analyst Review screen and the Mission screen call different review endpoints (AI service and OperationsService), with the same observable result. Ticket de-duplication is enforced in the application, and `MaintenanceTickets.AnomalyId` has no unique index. The concurrent tests passed, but a unique index would guarantee it. Test data: 5 tickets were created on mission MS-…-942 (assigned to the mission technician), and the test report draft was deleted.

**§5.5 — replace the AI clause** "RabbitMQ asynchronous workers process AI analysis … without deadlocks" with:

> The AI service meets AI-SLA-1 and AI-SLA-2 on the deployed T4 endpoint (server p95 43–138 ms, warm round-trip 0.6–0.9 s; 30-minute soak with 0 errors). Known limitations: about 10 s cold start, one GPU container, and the 50-concurrent load at the 5 s limit (Section III.6). End-to-end through the backend (III.7, III.8): all AI-path scenarios passed, including bridge restart and a 70 s bridge outage, with no lost or duplicated jobs. After the AI-side fixes, defect classes are reported separately and 50 concurrent uploads complete within p95 21.2 s. Open backend items: uploads above ~30 MB fail (DEF-014), confirmations through the AI-service routes log a consumer error (DEF-015), and reanalysis duplicates detections (DEF-016).
