namespace MetaQuery.Api

open System
open MetaQuery.Application
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.DependencyInjection
open OpenTelemetry
open OpenTelemetry.Exporter
open OpenTelemetry.Metrics
open OpenTelemetry.Resources
open OpenTelemetry.Trace

/// Registration of the telemetry SDK in the service.
[<RequireQualifiedAccess>]
module Telemetry =
    /// The collector address from `MetaQuery:Telemetry:OtlpEndpoint` or, failing that, from the
    /// standard `OTEL_EXPORTER_OTLP_ENDPOINT` variable. Export stays off without one.
    let otlpEndpoint (configuration: IConfiguration) : Uri option =
        let configured =
            if String.IsNullOrWhiteSpace(configuration["MetaQuery:Telemetry:OtlpEndpoint"]) then
                Environment.GetEnvironmentVariable "OTEL_EXPORTER_OTLP_ENDPOINT"
            else
                configuration["MetaQuery:Telemetry:OtlpEndpoint"]

        match configured with
        | null -> None
        | value when String.IsNullOrWhiteSpace(value) -> None
        | value -> Configuration.parseAddress "MetaQuery:Telemetry:OtlpEndpoint" (value.Trim())

    /// Subscribes the SDK to the engine's meter and activity source, to the runtime meter and
    /// to ASP.NET Core request traces. A configured address adds OTLP export.
    let register (services: IServiceCollection) (endpoint: Uri option) =
        let telemetry =
            services
                .AddOpenTelemetry()
                .ConfigureResource(fun resource -> resource.AddService("MetaQuery", serviceVersion = "0.1.0") |> ignore)

        telemetry
            .WithMetrics(fun metrics ->
                metrics.AddMeter(Instrumentation.DefaultName).AddMeter("System.Runtime")
                |> ignore)
            .WithTracing(fun tracing ->
                tracing.AddSource(Instrumentation.DefaultName).AddSource("Microsoft.AspNetCore")
                |> ignore)
        |> ignore

        match endpoint with
        | None -> ()
        | Some address ->
            telemetry
                .WithMetrics(fun metrics ->
                    metrics.AddOtlpExporter(fun options -> options.Endpoint <- address) |> ignore)
                .WithTracing(fun tracing ->
                    tracing.AddOtlpExporter(fun options -> options.Endpoint <- address) |> ignore)
            |> ignore
