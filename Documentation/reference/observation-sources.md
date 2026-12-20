---
title: Observation source contract
description: Contributor obligations for configuring, registering, and verifying sources and payloads in the Prologue capture pipeline.
---

Use this contract when changing a capture source or adding a payload. The source families have different
lifecycles, but they all publish metadata as `Observation` values to the capture pipeline. See
[Capture sources](capture-sources.md) for what operators can enable today.

## Configuration

Bind capture settings under `Prologue` using `PrologueOptions`. Top-level `SqlServer` and `Postgres` lists
belong to the default service. Each named service in `Services` has its own database lists and can claim
YARP clusters and OpenTelemetry `service.name` values. Empty claim lists use the service's own name.
The shared OTLP listener is configured by `Prologue.OpenTelemetry`; YARP routes and clusters are configured
at the root under `ReverseProxy`. `Program.cs` resolves a startup snapshot for source registration; changing
it does not add new hosted sources or map new OTLP endpoints in a running Extractor.

Code: `Source/Configuration/PrologueOptions.cs`, `Source/Configuration/ServiceOptions.cs`,
`Source/Extractor/Capturing/CaptureServices.cs`, and `Source/Extractor/Program.cs`.

## Registration and lifecycle

Register each family explicitly in the Extractor host. The shared boundary is publication through
`IObservationChannel`, not a common source lifecycle interface. There is no assembly scanning or plug-in loading.

| Lifecycle shape | Host behavior | Code |
|---|---|---|
| Hosted database watchers | `AddSqlServerSources` and `AddPostgresSources` each add one `IHostedService` (`BackgroundService`) per entry in the default and named services' lists. Empty lists add no watcher. | `Source/Extractor/Sources/SqlServer/SqlServerSourceExtensions.cs`, `Source/Extractor/Sources/Postgres/PostgresSourceExtensions.cs` |
| YARP transforms | `AddHttpCommandSource` registers YARP and the `CommandCaptureTransform` provider. The host maps the reverse proxy, with the shadowing pipeline only when rules are configured. Capture happens in the response transform for a proxied command, not in a background worker. | `Source/Extractor/Program.cs`, `Source/Extractor/Sources/Http/HttpCommandSourceExtensions.cs`, `Source/Extractor/Sources/Http/CommandCaptureTransform.cs` |
| Mapped OTLP endpoints | When `OpenTelemetry.Enabled` is true, `AddOpenTelemetrySource` registers the receivers' dependencies and `MapOpenTelemetrySource` exposes HTTP `POST /v1/traces`, `/v1/metrics`, and `/v1/logs` plus the three gRPC export services. Exports trigger capture; no watcher is started. | `Source/Extractor/Program.cs`, `Source/Extractor/Sources/OpenTelemetry/OpenTelemetrySourceExtensions.cs` |

## Startup, cancellation, retry, and failure

- **SQL Server:** Open the database, prepare CDC when configured, and attempt to publish its schema before
  watching for new changes. If no capture instances exist, log that there is nothing to watch. A watch failure
  is logged and the watch is restarted after the poll interval, starting from the new current LSN; this is not
  a replay guarantee. Connection, polling, publication, and retry delay use the host stopping token. A schema
  already published by this watcher is not repeated on reconnect. See
  `Source/Extractor/Sources/SqlServer/SqlServerChangeSource.cs` and
  `Source/Extractor/Sources/SqlServer/SqlServerChangeCapturePreparer.cs`.
- **PostgreSQL:** Retry connection/readiness errors after five seconds. If the server reports that `wal_level`
  or the role does not permit logical replication, log the prerequisite and stop that watcher. Once ready, ensure
  the replication infrastructure, attempt to publish schema once, and stream committed changes. Log and retry
  watch failures after five seconds. Setup, streaming, publication, and retries use the host stopping token. See
  `Source/Extractor/Sources/Postgres/PostgresChangeSource.cs` and
  `Source/Extractor/Sources/Postgres/PostgresReplicationPreparer.cs`.
- **HTTP:** Timestamp on request and publish the command after the proxied response provides a status. Publication
  uses `RequestAborted`; the transform has no independent retry or error recovery. See
  `Source/Extractor/Sources/Http/CommandCaptureTransform.cs`.
- **OTLP:** Use request or RPC cancellation when publishing and forwarding. With no configured upstream for the
  protocol, return an empty export response. OTLP/HTTP logs non-cancellation parse or capture failures and still
  attempts to forward the original export; a forwarding exception other than cancellation is logged and falls
  back to an empty response. The gRPC receivers and their forwarders do not catch capture or upstream errors or
  implement a retry loop. See `Source/Extractor/Sources/OpenTelemetry/OtlpHttpProxy.cs`,
  `Source/Extractor/Sources/OpenTelemetry/OtlpTraceGrpcService.cs`, and
  `Source/Extractor/Sources/OpenTelemetry/GrpcTraceForwarder.cs` for the trace implementation of the gRPC pattern.

## Metadata boundary

Construct a metadata payload before publishing. Forwarding a request or export is not permission to store its
contents. The exclusions below are the **Never captures** rules in [Capture sources](capture-sources.md).

| Source | Never captures | Code enforcing the boundary |
|---|---|---|
| SQL Server | Row values. | `Source/Extractor/Sources/SqlServer/SqlServerCdcReader.cs` selects CDC metadata only. |
| PostgreSQL | Row values. | `Source/Extractor/Sources/Postgres/PostgresReplicationReader.cs` drains tuples without recording values and records relation metadata. |
| HTTP | `GET`/read traffic and request or response bodies. | `Source/Extractor/Sources/Http/CommandCaptureTransform.cs` emits only for `POST`, `PUT`, and `DELETE`, with method, path including query string, response status, and trace ID when present. |
| OpenTelemetry | Log bodies, metric measurements, and attribute values outside the configured `attributeKeys` allowlist. | `Source/Extractor/Sources/OpenTelemetry/OtlpCaptureFilter.cs`, `Source/Extractor/Sources/OpenTelemetry/SpanObservationFactory.cs`, `Source/Extractor/Sources/OpenTelemetry/MetricObservationFactory.cs`, and `Source/Extractor/Sources/OpenTelemetry/LogObservationFactory.cs` project signal metadata rather than persisting the export. |

Metadata is not necessarily free of sensitive data: paths can include query strings, and names, identifiers,
and allowlisted attribute values are captured. Do not put secrets in those fields.

## Payload discriminator and compatibility

`ObservationPayload` declares the canonical `[JsonDerivedType]` set and the JSON `type` discriminator.
`CaptureSerialization` provides the JSON options, and `CaptureStorage` explicitly registers the same discriminator
strings in the corresponding BSON class maps. Payload changes in this contract are additive only: preserve
existing discriminator strings and the ability to read existing captures. Removing or renaming a discriminator
requires versioning and a migration, not just an edit to the attribute or BSON map. An older reader is not
expected to understand a new discriminator, so update consumers before emitting it.

A new `[JsonDerivedType]` needs a JSON round-trip through `CaptureSerialization`, a MongoDB serializer round-trip,
and an Interpreter path that consumes it or explicitly ignores it. The BSON round-trip uses Storage's real
serializer registrations in memory; it does not need a live MongoDB server.

Code: `Source/Contracts/ObservationPayload.cs`, `Source/Contracts/CaptureSerialization.cs`,
`Source/Storage/CaptureStorage.cs`, and `Source/Storage/for_CaptureStorage/when_round_tripping_an_observation_payload.cs`.

## Correlation

An observation carries a source kind, occurrence time, and payload; sources publish observations, not inferred
relationships. `CorrelationWorker` feeds them to `ICorrelator`. Within a service, `TimeWindowCorrelator` lets a
settled HTTP command claim unclaimed transaction, span, metric, or log evidence within the window after the
command. A span or log whose non-empty trace ID matches the command's `traceparent` trace ID can also be claimed
outside that window if it is still pending. Database transactions have no trace ID; time alone is a heuristic,
not proof of causation.

Decide explicitly whether a new payload can be command evidence. Schema observations are deliberately
uncorrelated with commands. Settled spans and logs that no command claimed are grouped by non-empty trace ID;
those without a trace ID, and other unclaimed observations, settle into individual standalone captures.

Code: `Source/Contracts/Observation.cs`, `Source/Extractor/Capturing/CorrelationWorker.cs`,
`Source/Extractor/Capturing/ICorrelator.cs`, and `Source/Extractor/Capturing/TimeWindowCorrelator.cs`.

## Service attribution

Set the service before publishing. The hosted database sources get a `ServiceObservationChannel` that stamps
all their observations with their configured owner. HTTP gets its service from the routed YARP cluster and OTLP
from the resource's `service.name`. Unclaimed clusters belong to the default service. Unclaimed telemetry goes
to the default service only if its `OpenTelemetry.ServiceNames` filter accepts it (an empty filter accepts all).
Two named services claiming the same cluster or telemetry name fail startup. Correlation never joins evidence
across services, even when trace IDs match.

Code: `Source/Extractor/Capturing/ServiceObservationChannel.cs`, `Source/Extractor/Capturing/CaptureServices.cs`,
`Source/Extractor/Sources/Http/CommandCaptureTransform.cs`, `Source/Extractor/Sources/OpenTelemetry/OtlpCaptureFilter.cs`,
and `Source/Extractor/Capturing/TimeWindowCorrelator.cs`.

## Interpreter handling

The Interpreter uses `HeuristicModelBuilder`, which groups captures by service, indexes each service's schema,
and analyzes its command, transaction, and span payloads into provisional slices. `EvidenceFormatter` exposes
these behaviors and schema to optional refinement. Logs and metrics stay in captures but are explicitly ignored
by interpretation. For a new type, show its effect on the model or declare it ignored beside the consumer and
verify it contributes no model evidence.

Code: `Source/Interpreter/ServiceHost.cs`, `Source/Interpretation/HeuristicModelBuilder.cs`,
`Source/Interpretation/CaptureAnalyzer.cs`, `Source/Interpretation/SchemaIndex.cs`,
`Source/Interpretation/EvidenceFormatter.cs`, and
`Source/Interpretation/for_HeuristicModelBuilder/when_interpreting_an_observation_payload.cs`.

## Contributor checklist

- [ ] **Serialization:** Extend the JSON matrix with a populated example using the new discriminator. Verify older captures still read.
- [ ] **Persistence:** Register the BSON class map with the same discriminator. Extend the no-server round-trip matrix and verify the restored payload's type and values.
- [ ] **Correlation:** Cover time or trace association as applicable, standalone evidence, and separation between named services.
- [ ] **Denied data:** Put sentinel values in prohibited inputs and assert they never appear in the published or serialized observation.
- [ ] **Interpretation:** Add a consume-or-ignore case in the Interpreter matrix. Assert the observable model effect or lack of evidence.
- [ ] **End-to-end fixture:** Drive a real source trigger with synthetic input, check the persisted capture and service attribution, and verify its Interpreter outcome. Use `Samples/Library/Tests/Extraction/when_simulating_load/and_the_run_completes.cs` as an example of waiting for captures caused by a run.
