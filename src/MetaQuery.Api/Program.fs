namespace MetaQuery.Api

open System
open System.Collections.Generic
open System.IO
open System.Text.Json
open MetaQuery.Application
open MetaQuery.Core
open MetaQuery.Storage.InMemory
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Http.Json
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open Microsoft.OpenApi

type Program() = class end

module ProgramEntry =
    let private configureOpenApi (builder: WebApplicationBuilder) =
        builder.Services.AddOpenApi(
            "v1",
            fun options ->
                options.AddDocumentTransformer(fun document _ _ ->
                    document.Info.Title <- "MetaQuery API"
                    document.Info.Version <- "0.1.0"

                    document.Info.Description <-
                        "REST API модуля MetaQuery (v0.1) для выполнения XQuery-подобных запросов к метаграфу."

                    for KeyValue(_, pathItem) in document.Paths do
                        match pathItem.Operations with
                        | null -> ()
                        | operations ->
                            for KeyValue(_, operation) in operations do
                                match operation.Responses with
                                | null -> ()
                                | responses ->
                                    match responses.TryGetValue("503") with
                                    | true, (:? OpenApiResponse as response503) ->
                                        let headers =
                                            match response503.Headers with
                                            | null ->
                                                let created = Dictionary<string, IOpenApiHeader>()
                                                response503.Headers <- created
                                                created :> IDictionary<string, IOpenApiHeader>
                                            | existing -> existing

                                        if not (headers.ContainsKey("Retry-After")) then
                                            let header = OpenApiHeader()
                                            header.Description <- "Время ожидания перед повторным запросом в секундах."
                                            header.Required <- true
                                            let schema = OpenApiSchema()
                                            schema.Type <- Nullable(JsonSchemaType.Integer)
                                            header.Schema <- schema
                                            headers["Retry-After"] <- header
                                    | _ -> ()

                    System.Threading.Tasks.Task.CompletedTask)
                |> ignore
        )
        |> ignore

    [<EntryPoint>]
    let main args =
        let builder = WebApplication.CreateBuilder(args)

        builder.WebHost.ConfigureKestrel(fun kestrel -> kestrel.Limits.MaxRequestBodySize <- Nullable<int64>())
        |> ignore

        builder.Services.Configure<JsonOptions>(fun (options: JsonOptions) ->
            options.SerializerOptions.PropertyNamingPolicy <- JsonNamingPolicy.CamelCase)
        |> ignore

        builder.Services.AddSingleton<ApiOptions>(fun sp ->
            let configuration =
                sp.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()

            Configuration.load configuration builder.Environment.ContentRootPath)
        |> ignore

        builder.Services.AddSingleton<Limits>(fun sp -> sp.GetRequiredService<ApiOptions>().Limits)
        |> ignore

        builder.Services.AddSingleton<IGraphRepository>(fun sp ->
            let apiOptions = sp.GetRequiredService<ApiOptions>()

            match FixtureLoader.load apiOptions.Storage.FixturePath with
            | Ok fixture -> InMemoryGraphRepository(fixture) :> IGraphRepository
            | Error message ->
                raise (
                    InvalidOperationException(
                        $"Failed to load fixture from '{apiOptions.Storage.FixturePath}': {message}"
                    )
                ))
        |> ignore

        builder.Services.AddSingleton<IMetaQueryEngine>(fun sp ->
            let repository = sp.GetRequiredService<IGraphRepository>()
            let limits = sp.GetRequiredService<Limits>()
            let logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger<QueryService>()
            QueryService(repository, limits, logger) :> IMetaQueryEngine)
        |> ignore

        builder.Services.AddSingleton<ExampleDto array>(fun sp ->
            let apiOptions = sp.GetRequiredService<ApiOptions>()
            Examples.load apiOptions.ExamplesPath)
        |> ignore

        configureOpenApi builder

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
