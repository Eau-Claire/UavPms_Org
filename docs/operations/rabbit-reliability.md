# RabbitMQ reliability (BE-REQ-213)

Publishers share a lazy service connection and await mandatory broker confirmation. Outbox rows retry with delayed backoff and park after ten failures without blocking later entries. Identity's legacy OtpGenerated may ignore only a confirmed no-route return; the email is sent on its existing direct path.

Notification's nine .v2 queues use prefetch 10, three delayed 15-second retries and a durable per-consumer dead queue. Inbox keys are (EventId, ConsumerName); the local SQL transaction commits before ACK. The inbox does not promise exactly-once SignalR or external email across a process crash.

## Cutover checklist (operator approval required)

1. Rehearse the Operations-owned additive migration via the existing workflow in staging before deploying code. Do not apply a migration by hand to shared databases.
2. Coordinate a short publishing pause and wait for the old queue consumers to finish the backlog. Check messages ready and unacknowledged, including old routes. If backlog does not drain, stop and preserve it; do not purge.
3. Stop old Notification readers before enabling new readers. Start the versioned consumer topology and verify bindings and test processing before resuming publishing. On approved cutover, remove legacy bindings only after confirming old queues are empty. Never run old and new bound readers together.
4. Retain old queues for rollback/inspection until the operator explicitly approves retirement. Rollback requires pausing publishing again and handling any .v2 backlog before reverting consumers.
5. Confirm service-local readiness at /_internal/health (not proxied via the public Gateway); no client/API contract changes. Redis is checked where it is configured as an app dependency.

No production migration, binding, queue purge or deployment is part of this local implementation.