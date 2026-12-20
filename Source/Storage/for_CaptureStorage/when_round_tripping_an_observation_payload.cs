// Copyright (c) Cratis. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if DEBUG
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace Cratis.Prologue.Storage.for_CaptureStorage;

public class when_round_tripping_an_observation_payload : given.registered_serializers
{
    static readonly DateTimeOffset _occurred = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static IEnumerable<object[]> PayloadTypes => typeof(ObservationPayload)
        .GetCustomAttributes<JsonDerivedTypeAttribute>()
        .Select(attribute => new object[] { attribute.DerivedType });

    [Theory]
    [MemberData(nameof(PayloadTypes))]
    public void should_preserve_the_payload_over_json(Type payloadType)
    {
        var (capture, expected) = Example(payloadType);

        var json = JsonSerializer.Serialize(capture, CaptureSerialization.Options);
        var restored = JsonSerializer.Deserialize<Capture>(json, CaptureSerialization.Options)!;

        ShouldPreservePayload(restored, payloadType, expected);
    }

    [Theory]
    [MemberData(nameof(PayloadTypes))]
    public void should_preserve_the_payload_in_mongodb(Type payloadType)
    {
        var (capture, expected) = Example(payloadType);

        var document = capture.ToBsonDocument();
        var restored = BsonSerializer.Deserialize<Capture>(document);

        ShouldPreservePayload(restored, payloadType, expected);
        var discriminator = document["entries"].AsBsonArray[0]["payload"]["_t"].AsBsonArray[^1];
        discriminator.AsString.ShouldEqual(expected.GetProperty("type").GetString());
    }

    static void ShouldPreservePayload(Capture restored, Type payloadType, JsonElement expected)
    {
        var payload = restored.Entries.Single().Payload;
        payload.GetType().ShouldEqual(payloadType);
        var actual = JsonSerializer.SerializeToElement(payload, CaptureSerialization.Options);
        JsonElement.DeepEquals(actual, expected).ShouldBeTrue();
    }

    static (Capture Capture, JsonElement Expected) Example(Type payloadType)
    {
        (SourceKind source, string json) = payloadType.Name switch
        {
            nameof(DatabaseTransactionObserved) => (SourceKind.SqlServer, """
                {
                    "type": "database-transaction", "engine": "sqlserver", "database": "Library", "transactionId": "tx1",
                    "tables": [{ "schema": "dbo", "table": "Authors", "operation": 0, "columns": ["Name"] }]
                }
                """),
            nameof(DatabaseSchemaObserved) => (SourceKind.SqlServer, """
                {
                    "type": "database-schema", "engine": "sqlserver", "database": "Library", "source": "library-db",
                    "tables": [{
                        "schema": "dbo", "table": "Authors",
                        "columns": [{ "name": "Name", "dataType": "nvarchar", "maxLength": 200, "isNullable": false,
                                      "isIdentity": false, "defaultExpression": "" }],
                        "primaryKey": [], "foreignKeys": [], "uniqueConstraints": [{ "name": "UniqueName", "columns": ["Name"] }]
                    }]
                }
                """),
            nameof(HttpCommandObserved) => (SourceKind.Http, """
                { "type": "http-command", "method": "POST", "path": "/authors", "statusCode": 201,
                  "traceId": "0123456789abcdef0123456789abcdef" }
                """),
            nameof(TelemetryObserved) => (SourceKind.OpenTelemetry, """
                { "type": "telemetry", "traceId": "0123456789abcdef0123456789abcdef", "spanId": "0123456789abcdef",
                  "parentSpanId": "", "name": "RegisterAuthor", "kind": "Server", "serviceName": "catalog",
                  "statusCode": 1, "durationMilliseconds": 5, "attributeKeys": ["http.route"],
                  "attributes": { "http.route": "/authors" } }
                """),
            nameof(MetricObserved) => (SourceKind.OpenTelemetry, """
                { "type": "metric", "name": "registrations", "kind": "Sum", "unit": "1", "serviceName": "catalog",
                  "dataPointCount": 2, "attributeKeys": ["component"], "attributes": { "component": "authors" } }
                """),
            nameof(LogObserved) => (SourceKind.OpenTelemetry, """
                { "type": "log", "traceId": "0123456789abcdef0123456789abcdef", "spanId": "0123456789abcdef",
                  "severityText": "Information", "severityNumber": 9, "serviceName": "catalog", "scopeName": "registrations",
                  "attributeKeys": ["component"], "attributes": { "component": "authors" } }
                """),
            _ => throw new InvalidOperationException($"No round-trip example for {payloadType.Name}.")
        };

        var expected = JsonElement.Parse(json);
        var payload = expected.Deserialize<ObservationPayload>(CaptureSerialization.Options)!;
        return (new Capture(Guid.NewGuid(), _occurred, [new Observation(source, _occurred, payload)]), expected);
    }
}
#endif
