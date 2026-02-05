using System.Diagnostics;
using Epoch.Core;

namespace Epoch.OpenTelemetry;

/// <summary>
/// OpenTelemetry integration for Epoch.
/// Emits traces and spans for state changes, queries, and replays,
/// enabling distributed tracing across microservices.
/// </summary>
public static class EpochActivitySource
{
    public static readonly ActivitySource Source = new("Epoch.TimeTravel", "1.0.0");

    /// <summary>Start a span for a state change capture.</summary>
    public static Activity? StartStateChangeCapture(string entityType, string entityId, ChangeType changeType)
    {
        Activity? activity = Source.StartActivity("epoch.state_change.capture", ActivityKind.Internal);
        activity?.SetTag("epoch.entity_type", entityType);
        activity?.SetTag("epoch.entity_id", entityId);
        activity?.SetTag("epoch.change_type", changeType.ToString());
        return activity;
    }

    /// <summary>Start a span for a point-in-time query.</summary>
    public static Activity? StartPointInTimeQuery(string entityType, string entityId, DateTime timestamp)
    {
        Activity? activity = Source.StartActivity("epoch.query.point_in_time", ActivityKind.Internal);
        activity?.SetTag("epoch.entity_type", entityType);
        activity?.SetTag("epoch.entity_id", entityId);
        activity?.SetTag("epoch.timestamp", timestamp.ToString("o"));
        return activity;
    }

    /// <summary>Start a span for a timeline query.</summary>
    public static Activity? StartTimelineQuery(string entityType, string entityId)
    {
        Activity? activity = Source.StartActivity("epoch.query.timeline", ActivityKind.Internal);
        activity?.SetTag("epoch.entity_type", entityType);
        activity?.SetTag("epoch.entity_id", entityId);
        return activity;
    }

    /// <summary>Start a span for a diff computation.</summary>
    public static Activity? StartDiffQuery(string entityType, string entityId, DateTime from, DateTime to)
    {
        Activity? activity = Source.StartActivity("epoch.query.diff", ActivityKind.Internal);
        activity?.SetTag("epoch.entity_type", entityType);
        activity?.SetTag("epoch.entity_id", entityId);
        activity?.SetTag("epoch.diff.from", from.ToString("o"));
        activity?.SetTag("epoch.diff.to", to.ToString("o"));
        return activity;
    }

    /// <summary>Start a span for a request replay.</summary>
    public static Activity? StartReplay(string requestId, string targetBaseUrl)
    {
        Activity? activity = Source.StartActivity("epoch.replay", ActivityKind.Client);
        activity?.SetTag("epoch.replay.request_id", requestId);
        activity?.SetTag("epoch.replay.target", targetBaseUrl);
        return activity;
    }

    /// <summary>Start a span for anomaly detection.</summary>
    public static Activity? StartAnomalyDetection(string entityType, string entityId)
    {
        Activity? activity = Source.StartActivity("epoch.anomaly.detect", ActivityKind.Internal);
        activity?.SetTag("epoch.entity_type", entityType);
        activity?.SetTag("epoch.entity_id", entityId);
        return activity;
    }

    /// <summary>Start a span for state machine inference.</summary>
    public static Activity? StartStateMachineInference(string entityType, string propertyName)
    {
        Activity? activity = Source.StartActivity("epoch.state_machine.infer", ActivityKind.Internal);
        activity?.SetTag("epoch.entity_type", entityType);
        activity?.SetTag("epoch.property", propertyName);
        return activity;
    }

    /// <summary>Record result metadata on an activity.</summary>
    public static void RecordResult(Activity? activity, int count, bool success = true)
    {
        activity?.SetTag("epoch.result.count", count);
        activity?.SetTag("epoch.result.success", success);
        activity?.SetStatus(success ? ActivityStatusCode.Ok : ActivityStatusCode.Error);
    }
}
