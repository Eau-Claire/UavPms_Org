# BE-REQ-212: Direct asynchronous Modal inference
Status: FROZEN
Owner: Bu (DUYỆT BE-REQ-212)
FR-001: Once mission-event, existing-media or standalone analysis persists its authorized run, the service shall consume that durable PostgreSQL run without emitting AIAnalysisRequestedEvent. Retain upload, outbox, result, and notification business semantics; supersedes the legacy request-outbox transport assertion only.
FR-002: When given eligible media, the worker shall call configured HTTPS Modal without redirects, enforcing size, timeout, bounded transient retries and an exclusive worker claim, then submit the mapped command through MediatR. An interrupted active run shall become Failed; queued jobs shall wait their turn.
FR-003: Video shall be validated, sampled at 1 fps, deduplicated and store clean frames using existing MinIO conventions. Stable detection IDs shall preserve idempotency.
HC-01: REST/OpenAPI/API index, RBAC, scoring, inter-service events, and migration history unchanged.
HC-02: Remove only legacy inference Rabbit transports and local bridge service; never purge broker queues, operate production or modify external AI repo. Cutover is separately owned.
HC-03: URL and proxy credentials from environment, no credentials, endpoint URL or raw media in logs. Test fakes only.