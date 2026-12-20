// Copyright (c) Cratis. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Frozen;
using Cratis.Prologue.Contracts;
using Cratis.Prologue.Interpreter.Contracts;

namespace Cratis.Prologue.Interpretation;

/// <summary>
/// Represents an <see cref="IBuildHeuristicModel"/> that analyzes every capture into provisional slices and
/// aggregates the drafts that describe the same behavior into a single module → feature → slice tree. Any
/// <see cref="DatabaseSchemaObserved"/> observations among the captures are indexed first so the analysis can
/// join the observed schema to the transactions it governs. Captures of a named service are analyzed against that
/// service's own schema and become a module named after the service, so two services never merge into one module.
/// </summary>
public class HeuristicModelBuilder : IBuildHeuristicModel
{
    // Retained as capture evidence but deliberately not used to infer or refine the model.
    internal static IReadOnlySet<Type> IgnoredPayloadTypes { get; } =
        new[] { typeof(MetricObserved), typeof(LogObserved) }.ToFrozenSet();

    /// <inheritdoc/>
    public ExtractionResult Build(Guid prologueId, IReadOnlyList<Capture> captures)
    {
        var drafts = captures
            .GroupBy(capture => capture.Service)
            .SelectMany(service => AnalyzeService(service.Key, [.. service]))
            .ToList();
        var modules = drafts
            .GroupBy(draft => draft.Module)
            .Select(moduleGroup => new ExtractedModule(moduleGroup.Key, BuildFeatures(moduleGroup)))
            .ToList();

        return new ExtractionResult(prologueId, modules);
    }

    static IEnumerable<SliceDraft> AnalyzeService(ServiceName service, IReadOnlyList<Capture> captures)
    {
        var schema = SchemaIndex.From(captures);
        var drafts = captures.SelectMany(capture => CaptureAnalyzer.Analyze(capture, schema));

        return service.IsDefault ? drafts : drafts.Select(draft => draft with { Module = Naming.Pascalize(service.Value) });
    }

    static IReadOnlyList<ExtractedFeature> BuildFeatures(IEnumerable<SliceDraft> moduleDrafts) =>
    [
        .. moduleDrafts
            .GroupBy(draft => draft.Feature)
            .Select(featureGroup => new ExtractedFeature(featureGroup.Key, [], BuildSlices(featureGroup)))
    ];

    static IReadOnlyList<ExtractedSlice> BuildSlices(IEnumerable<SliceDraft> featureDrafts)
    {
        var behaviors = featureDrafts
            .GroupBy(draft => (draft.Name, draft.Type, Command: string.Join("And", draft.Commands.Select(command => command.Name))))
            .ToList();
        return
        [
            .. behaviors.Select(group => BuildSlice(
                behaviors.Count(candidate => candidate.Key.Name == group.Key.Name && candidate.Key.Type == group.Key.Type) > 1
                    ? group.Key.Command
                    : group.Key.Name,
                group))
        ];
    }

    static ExtractedSlice BuildSlice(string name, IEnumerable<SliceDraft> drafts) =>
        new(
            name,
            drafts.First().Type,
            Merge(drafts.SelectMany(draft => draft.Commands), command => command.Name),
            Merge(drafts.SelectMany(draft => draft.Events), @event => @event.Name),
            Merge(drafts.SelectMany(draft => draft.ReadModels), readModel => readModel.Name),
            MergeProjections(drafts.SelectMany(draft => draft.Projections)),
            Merge(drafts.SelectMany(draft => draft.Constraints), constraint => constraint.Name));

    static IReadOnlyList<T> Merge<T>(IEnumerable<T> items, Func<T, string> keySelector) =>
    [
        .. items
            .GroupBy(keySelector)
            .Select(group => group.First())
    ];

    // Merge projections that build the same read model, unioning the events they consume — otherwise a read model
    // evidenced by several captures (for example authors created in one and deleted in another) would keep only the
    // first capture's events, so its downstream slice would reference the create event but not the delete.
    static IReadOnlyList<ExtractedProjection> MergeProjections(IEnumerable<ExtractedProjection> projections) =>
    [
        .. projections
            .GroupBy(projection => projection.Name)
            .Select(group => new ExtractedProjection(
                group.Key,
                [.. group.SelectMany(projection => projection.SourceEvents).Distinct(StringComparer.OrdinalIgnoreCase)]))
    ];
}
