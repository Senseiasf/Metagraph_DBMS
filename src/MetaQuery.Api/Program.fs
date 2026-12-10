namespace MetaQuery.Api

open System
open System.IO
open System.Text.Json
open System.Threading.Tasks
open MetaQuery.Application
open MetaQuery.Core
open MetaQuery.Storage.InMemory
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Http.Json
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging

type Program() = class end

module ProgramEntry =
    /// Resolves the settings when the host starts: an invalid storage setting stops the service
    /// before it accepts traffic.
    type private SettingsValidation(serviceProvider: IServiceProvider) =
        interface IHostedService with
            member _.StartAsync(_) =
                serviceProvider.GetRequiredService<ApiOptions>() |> ignore
                Task.CompletedTask

            member _.StopAsync(_) = Task.CompletedTask

    [<EntryPoint>]
    let main args =
        let builder = WebApplication.CreateBuilder(args)

        builder.WebHost.ConfigureKestrel(fun kestrel -> kestrel.Limits.MaxRequestBodySize <- Nullable<int64>())
        |> ignore

        builder.Services.Configure<JsonOptions>(fun (options: JsonOptions) ->
            options.SerializerOptions.PropertyNamingPolicy <- JsonNamingPolicy.CamelCase)
        |> ignore

        // Settings are resolved from the configuration the host has assembled, not from the one
        // visible while services are being registered.
        let apiOptions (services: IServiceProvider) =
            Configuration.load
                (services.GetRequiredService<IConfiguration>())
                (services.GetRequiredService<IHostEnvironment>().ContentRootPath)

        builder.Services.AddSingleton<ApiOptions>(apiOptions) |> ignore

        builder.Services.AddSingleton<Limits>(fun services -> (services.GetRequiredService<ApiOptions>()).Limits)
        |> ignore

        builder.Services.AddSingleton<Instrumentation>(fun _ -> Instrumentation())
        |> ignore

        GraphProviders.addMetagraphClient builder.Services (fun services ->
            match (services.GetRequiredService<ApiOptions>()).Storage with
            | Metagraph(baseUrl, requestTimeout, _) -> baseUrl, requestTimeout
            // Never created: the fixture provider does not use the client.
            | InMemory _ -> Uri "http://localhost/", TimeSpan.FromSeconds(1.0))

        builder.Services.AddSingleton<IGraphRepository>(fun services ->
            match (services.GetRequiredService<ApiOptions>()).Storage with
            | InMemory fixturePath ->
                match FixtureLoader.load fixturePath with
                | Ok fixture -> InMemoryGraphRepository(fixture) :> IGraphRepository
                | Error message ->
                    raise (InvalidOperationException($"Failed to load fixture from '{fixturePath}': {message}"))
            | Metagraph(_, _, revision) -> GraphProviders.metagraphRepository services revision)
        |> ignore

        builder.Services.AddHostedService<SettingsValidation>() |> ignore

        builder.Services.AddSingleton<QueryService>(fun services ->
            let repository = services.GetRequiredService<IGraphRepository>()
            let limits = services.GetRequiredService<Limits>()

            let logger =
                services.GetRequiredService<ILoggerFactory>().CreateLogger<QueryService>()

            let instrumentation = services.GetRequiredService<Instrumentation>()
            QueryService(repository, limits, logger, instrumentation))
        |> ignore

        builder.Services.AddSingleton<ICorrelatedMetaQueryEngine>(fun services ->
            services.GetRequiredService<QueryService>() :> ICorrelatedMetaQueryEngine)
        |> ignore

        builder.Services.AddSingleton<ExampleDto array>(fun services ->
            Examples.load (services.GetRequiredService<ApiOptions>()).ExamplesPath)
        |> ignore

        Telemetry.register builder.Services (Telemetry.otlpEndpoint builder.Configuration)
        builder.Services.AddOpenApi("v1", OpenApiContract.configure) |> ignore

        let app = builder.Build()

        if
            not (String.IsNullOrWhiteSpace(app.Environment.WebRootPath))
            && Directory.Exists(app.Environment.WebRootPath)
        then
            app.UseDefaultFiles() |> ignore
            app.UseStaticFiles() |> ignore

        app.MapOpenApi("/openapi/{documentName}.json") |> ignore
        Endpoints.map app
        app.Run()
        0
