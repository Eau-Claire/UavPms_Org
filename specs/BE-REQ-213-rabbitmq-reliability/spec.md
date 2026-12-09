# BE-REQ-213 — Reliable inter-service delivery
Status: FROZEN
Approved by Human Owner for GitHub #188.
FR-001: All four publishers shall lazily share a recoverable connection, publish durable messages with confirms and mandatory routing, and return errors when the broker has not confirmed delivery.
FR-002: Outbox dispatch shall persist delayed retries, stop after ten failed attempts, and allow later messages through. One Operations-owned additive EF migration owns the two time columns and unique event/consumer inbox.
FR-003: All nine Notification queues shall use .v2 paths, prefetch 10, bounded TTL retries and DLQ; a unique inbox transaction guards local effects before ACK. SignalR or external mail cannot be exactly once across process failure.
FR-004: Internal health checks shall expose dependency status without changing or publishing the Gateway contract. Preserve Modal policy unless necessary to meet the approved resilience behavior.
HC-01: Preserve existing routing/business events and no REST/OpenAPI/index changes.
HC-02: No refactoring auth/session, CI edits, production access, old queue purge, or schema owner changes. Identity scope only publisher/connection and internal health wiring.
Human Owner adjustment: legacy OtpGenerated must still use mandatory confirms, but Identity publisher may suppress only the confirmed Basic.Return (unroutable) for that event; no OTP service changes or queue.
