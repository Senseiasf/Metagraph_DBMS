namespace MetaQuery.Application

open System
open System.Diagnostics
open System.Diagnostics.Metrics

/// What the engine observed while executing one request. It carries no query text:
/// the query is represented by its SHA-256 hash and length.
type RequestObservation =
    {
        CorrelationId: string
        QuerySha256: string
        QueryLength: int
        Outcome: string
        DiagnosticCode: string
        Rows: int
        TotalMs: decimal
        LexParseMs: decimal
        SemanticPlanMs: decimal
        ExecutionMs: decimal
        ExceptionType: string
    }

/// Instruments published by the engine: the `MetaQuery` meter with a request counter and a
/// stage duration histogram, and the `MetaQuery` activity source. A telemetry SDK registered
/// by the host subscribes to both by name; without one the instruments stay idle.
type Instrumentation(?meterName: string, ?sourceName: string) =
    static let defaultName = "MetaQuery"

    // Both live as long as the engine that owns them.
    let meter = new Meter(defaultArg meterName defaultName, "0.1")
    let source = new ActivitySource(defaultArg sourceName defaultName, "0.1")

    let requests =
        meter.CreateCounter<int64>(
            "metaquery.requests",
            description = "Executed MetaQuery requests by outcome and diagnostic code."
        )

    let durations =
        meter.CreateHistogram<double>("metaquery.request.duration", "ms", "Duration of a request and of its stages.")

    /// The name the engine publishes its meter and activity source under.
    static member DefaultName = defaultName

    /// Counts the outcome and records the duration of the request and of its stages.
    member _.Record(observation: RequestObservation) =
        let mutable outcomeTags = TagList()
        outcomeTags.Add("metaquery.outcome", observation.Outcome)
        outcomeTags.Add("metaquery.code", observation.DiagnosticCode)
        requests.Add(1L, &outcomeTags)

        let stages =
            [
                "total", observation.TotalMs
                "lex_parse", observation.LexParseMs
                "semantic_plan", observation.SemanticPlanMs
                "execution", observation.ExecutionMs
            ]

        for stage, elapsed in stages do
            let mutable stageTags = TagList()
            stageTags.Add("metaquery.stage", stage)
            durations.Record(float elapsed, &stageTags)

    /// Opens the span of one query execution, or returns null when nobody traces.
    member _.StartActivity(correlationId: string) : Activity | null =
        let activity = source.StartActivity("MetaQuery.executeQuery", ActivityKind.Internal)

        match activity with
        | null -> ()
        | started -> started.AddTag("metaquery.correlation_id", correlationId) |> ignore

        activity

    /// Completes the span with the observed outcome.
    static member Complete(activity: Activity | null, observation: RequestObservation) =
        match activity with
        | null -> ()
        | started ->
            started.AddTag("metaquery.outcome", observation.Outcome) |> ignore
            started.AddTag("metaquery.code", observation.DiagnosticCode) |> ignore
            started.AddTag("metaquery.rows", observation.Rows) |> ignore

            if observation.Outcome = "storage_error" || observation.Outcome = "internal_error" then
                started.SetStatus(ActivityStatusCode.Error, observation.DiagnosticCode)
                |> ignore
