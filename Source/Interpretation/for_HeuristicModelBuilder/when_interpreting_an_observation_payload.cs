// Copyright (c) Cratis. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if DEBUG
using System.Reflection;
using System.Text.Json.Serialization;
using Cratis.Prologue.Contracts;

namespace Cratis.Prologue.Interpretation.for_HeuristicModelBuilder;

public class when_interpreting_an_observation_payload : Specification
{
    static readonly DateTimeOffset _occurred = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static TheoryData<Type> PayloadTypes =>
    [
        .. typeof(ObservationPayload)
            .GetCustomAttributes<JsonDerivedTypeAttribute>()
            .Select(attribute => attribute.DerivedType)
    ];

    [Theory]
    [MemberData(nameof(PayloadTypes))]
    public void should_use_the_evidence_or_explicitly_ignore_it(Type payloadType)
    {
        var (source, payload) = Example(payloadType);
        var evidence = CaptureFor(source, payload);

        // Schema evidence has an observable effect only when a transaction refers to the table it describes.
        Capture[] captures = payload is DatabaseSchemaObserved
            ? [evidence, CaptureFor(SourceKind.SqlServer, Transaction())]
            : [evidence];

        var model = new HeuristicModelBuilder().Build(Guid.Empty, captures);

        var slices = model.Modules.SelectMany(module => module.Features).SelectMany(feature => feature.Slices).ToList();
        if (HeuristicModelBuilder.IgnoredPayloadTypes.Contains(payloadType))
        {
            slices.Count.ShouldEqual(0);
            return;
        }

        var slice = slices.Single();
        var (actual, expected) = payload switch
        {
            HttpCommandObserved => (slice.Commands.Single().Name, "RegisterAuthor"),
            DatabaseTransactionObserved => (slice.ReadModels.Single().Name, "Author"),
            TelemetryObserved => (slice.Name, "RegisterAuthor"),
            DatabaseSchemaObserved => (slice.ReadModels.Single().Properties.Single().Type, "int"),
            _ => throw new InvalidOperationException($"No interpretation expectation for {payloadType.Name}.")
        };
        actual.ShouldEqual(expected);
    }

    static Capture CaptureFor(SourceKind source, ObservationPayload payload) =>
        new(Guid.NewGuid(), _occurred, [new Observation(source, _occurred, payload)]);

    static DatabaseTransactionObserved Transaction() =>
        new("sqlserver", "Library", "tx1", [new TableChange("dbo", "Authors", ChangeOperation.Insert, ["Age"])]);

    static (SourceKind Source, ObservationPayload Payload) Example(Type payloadType) => payloadType.Name switch
    {
        nameof(HttpCommandObserved) => (SourceKind.Http, new HttpCommandObserved("POST", "/api/authors/register", 201)),
        nameof(DatabaseTransactionObserved) => (SourceKind.SqlServer, Transaction()),
        nameof(DatabaseSchemaObserved) => (SourceKind.SqlServer, new DatabaseSchemaObserved(
            "sqlserver",
            "Library",
            "library-db",
            [new SchemaTable("dbo", "Authors", [new SchemaColumn("Age", "int", 0, IsNullable: false, IsIdentity: false)], [], [], [])])),
        nameof(TelemetryObserved) => (SourceKind.OpenTelemetry, new TelemetryObserved(
            "trace", "span", "", "RegisterAuthor", "Server", "catalog", 1, 5, [], new Dictionary<string, string>())),
        nameof(MetricObserved) => (SourceKind.OpenTelemetry, new MetricObserved(
            "registrations", "Sum", "1", "catalog", 2, [], new Dictionary<string, string>())),
        nameof(LogObserved) => (SourceKind.OpenTelemetry, new LogObserved(
            "trace", "span", "Information", 9, "catalog", "registrations", [], new Dictionary<string, string>())),
        _ => throw new InvalidOperationException($"No interpretation example for {payloadType.Name}.")
    };
}
#endif
