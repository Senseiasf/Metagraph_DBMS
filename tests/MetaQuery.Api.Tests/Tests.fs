namespace MetaQuery_Api_Tests

open System
open System.Collections.Generic
open System.IO
open System.Net
open System.Net.Http
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open MetaQuery.Api
open MetaQuery.Application
open MetaQuery.Core
open MetaQuery.Storage.InMemory
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Mvc.Testing
open Microsoft.AspNetCore.TestHost
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.DependencyInjection.Extensions
open Microsoft.Extensions.Logging
open Xunit

module private TestSupport =
    let repoRoot () =
        Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "../.."))

    let fixturePath () =
        Path.Combine(repoRoot (), "examples", "graph.fixture.json")

    let examplesPath () =
        Path.Combine(repoRoot (), "examples", "queries")

    let openApiSnapshotPath () =
        Path.Combine(repoRoot (), "docs", "api", "openapi.json")

    let createFactory
        (configureServices: (IServiceCollection -> unit) option)
        (configOverrides: (string * string) list)
        (webRootPath: string option)
        =
        let root = repoRoot ()

        (new WebApplicationFactory<MetaQuery.Api.Program>())
            .WithWebHostBuilder(fun builder ->
                builder.UseContentRoot(root) |> ignore

                match webRootPath with
                | Some path -> builder.UseWebRoot(path) |> ignore
                | None -> ()

                builder.ConfigureAppConfiguration(fun _ config ->
                    let settings = Dictionary<string, string | null>()
                    settings["MetaQuery:Storage:Provider"] <- "InMemory"
                    settings["MetaQuery:Storage:FixturePath"] <- fixturePath ()
                    settings["MetaQuery:ExamplesPath"] <- examplesPath ()

                    for key, value in configOverrides do
                        settings[key] <- value

                    config.AddInMemoryCollection(settings) |> ignore)
                |> ignore

                match configureServices with
                | Some configure -> builder.ConfigureTestServices(Action<IServiceCollection>(configure)) |> ignore
                | None -> ())

    let jsonContent (payload: string) =
        new StringContent(payload, Encoding.UTF8, "application/json")

    let readJsonAsync (response: HttpResponseMessage) =
        task {
            let! raw = response.Content.ReadAsStringAsync()
            return JsonElement.Parse(raw)
        }

type ApiTests() =
    [<Fact>]
    member _.PostQuery_StudentsCourse_Returns200WithTwoRows() =
        task {
            use factory = TestSupport.createFactory None [] None
            use client = factory.CreateClient()

            let body =
                """{"query":"for $s in elements(\"Student\") where $s.Course = 2 return { id: $s.Id, name: $s.Name }","parameters":{}}"""

            use request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/query")
            request.Headers.Add("X-Request-Id", "req-test-200")
            request.Content <- TestSupport.jsonContent body

            use! response = client.SendAsync(request)
            Assert.Equal(HttpStatusCode.OK, response.StatusCode)
            Assert.True(response.Headers.Contains("X-Request-Id"))

            let! json = TestSupport.readJsonAsync response
            Assert.True(json.GetProperty("ok").GetBoolean())
            Assert.False(String.IsNullOrWhiteSpace(json.GetProperty("correlationId").GetString()))

            let columns =
                json.GetProperty("columns").EnumerateArray()
                |> Seq.map (fun item -> item.GetString() |> Option.ofObj |> Option.defaultValue "")
                |> Seq.toArray

            Assert.Equal<string array>([| "id"; "name" |], columns)
            Assert.Equal(2, json.GetProperty("rows").GetArrayLength())
            Assert.Equal(0, json.GetProperty("diagnostics").GetArrayLength())

            let timings = json.GetProperty("timingsMs")
            Assert.True(timings.GetProperty("totalMs").GetDecimal() >= 0m)
            Assert.True(timings.GetProperty("lexParseMs").GetDecimal() >= 0m)
            Assert.True(timings.GetProperty("semanticPlanMs").GetDecimal() >= 0m)
            Assert.True(timings.GetProperty("executionMs").GetDecimal() >= 0m)
        }

    [<Fact>]
    member _.PostQuery_ExternalParameter_MissingReturns422MQ307AndProvidedReturns200() =
        task {
            use factory = TestSupport.createFactory None [] None
            use client = factory.CreateClient()

            let query =
                "declare variable $course external;\nfor $s in elements(\"Student\")\nwhere $s.Course = $course\nreturn { id: $s.Id, name: $s.Name }"

            let missingPayload =
                JsonSerializer.Serialize(
                    {|
                        query = query
                        parameters = Dictionary<string, obj>()
                    |}
                )

            use! missingResponse =
                client.PostAsync("/api/v1/query", TestSupport.jsonContent missingPayload)

            Assert.Equal(HttpStatusCode.UnprocessableEntity, missingResponse.StatusCode)
            let! missingJson = TestSupport.readJsonAsync missingResponse
            Assert.False(missingJson.GetProperty("ok").GetBoolean())
            let diag = missingJson.GetProperty("diagnostics").EnumerateArray() |> Seq.exactlyOne
            Assert.Equal("MQ307", diag.GetProperty("code").GetString())

            let validPayload =
                JsonSerializer.Serialize(
                    {|
                        query = query
                        parameters = {| course = 2 |}
                    |}
                )

            use! validResponse =
                client.PostAsync("/api/v1/query", TestSupport.jsonContent validPayload)

            Assert.Equal(HttpStatusCode.OK, validResponse.StatusCode)
            let! validJson = TestSupport.readJsonAsync validResponse
            Assert.True(validJson.GetProperty("ok").GetBoolean())
            Assert.Equal(2, validJson.GetProperty("rows").GetArrayLength())
        }

    [<Fact>]
    member _.PostQuery_UnknownVariable_Returns422WithSpan() =
        task {
            use factory = TestSupport.createFactory None [] None
            use client = factory.CreateClient()

            let queryPath =
                Path.Combine(TestSupport.repoRoot (), "examples", "queries", "unknown-variable.mq")

            let payload =
                JsonSerializer.Serialize(
                    {|
                        query = File.ReadAllText(queryPath)
                        parameters = {| |}
                    |}
                )

            use! response = client.PostAsync("/api/v1/query", TestSupport.jsonContent payload)
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode)
            Assert.True(response.Headers.Contains("X-Request-Id"))

            let! json = TestSupport.readJsonAsync response
            Assert.False(json.GetProperty("ok").GetBoolean())
            let diagnostic = json.GetProperty("diagnostics").EnumerateArray() |> Seq.exactlyOne
            Assert.Equal("MQ300", diagnostic.GetProperty("code").GetString())
            Assert.Equal("error", diagnostic.GetProperty("severity").GetString())
            Assert.Equal(2, diagnostic.GetProperty("start").GetProperty("line").GetInt32())
            Assert.Equal(7, diagnostic.GetProperty("start").GetProperty("column").GetInt32())
            Assert.Equal(2, diagnostic.GetProperty("end").GetProperty("line").GetInt32())
            Assert.Equal(9, diagnostic.GetProperty("end").GetProperty("column").GetInt32())
        }

    [<Fact>]
    member _.PostQuery_InvalidJsonAndSchemaViolations_Return400() =
        task {
            use factory = TestSupport.createFactory None [] None
            use client = factory.CreateClient()

            for broken in [ "{not-json"; """{"parameters":{}}"""; """{"query":"ok","extra":1}""" ] do
                use! response = client.PostAsync("/api/v1/query", TestSupport.jsonContent broken)
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode)
                Assert.True(response.Headers.Contains("X-Request-Id"))

                let! json = TestSupport.readJsonAsync response
                Assert.False(String.IsNullOrWhiteSpace(json.GetProperty("correlationId").GetString()))
                Assert.Equal("invalid_request", json.GetProperty("error").GetString())
                Assert.False(String.IsNullOrWhiteSpace(json.GetProperty("message").GetString()))
        }

    [<Fact>]
    member _.PostQuery_ExceedingMaxRequestBodyBytes_Returns413() =
        task {
            use factory =
                TestSupport.createFactory None [ "MetaQuery:Limits:MaxRequestBodyBytes", "64" ] None

            use client = factory.CreateClient()

            let largeQuery = String('a', 120)

            let payload =
                JsonSerializer.Serialize(
                    {|
                        query = largeQuery
                        parameters = {| |}
                    |}
                )

            use! response = client.PostAsync("/api/v1/query", TestSupport.jsonContent payload)
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode)
            Assert.True(response.Headers.Contains("X-Request-Id"))

            let! json = TestSupport.readJsonAsync response
            Assert.False(String.IsNullOrWhiteSpace(json.GetProperty("correlationId").GetString()))
            Assert.Equal("payload_too_large", json.GetProperty("error").GetString())
        }

    [<Fact>]
    member _.PostQuery_UnavailableRepository_Returns503WithRetryAfter() =
        task {
            let unavailableRepo =
                { new IGraphRepository with
                    member _.GetElementsByType(_, _, _) =
                        Task.FromResult(
                            Error(
                                ProviderUnavailable(
                                    "http://metagraph.local",
                                    InvalidOperationException("Connection refused")
                                )
                            )
                        )

                    member _.GetElementsByIds(_, _) = failwith "Unexpected"
                    member _.GetRelations(_, _, _, _, _) = failwith "Unexpected"
                    member _.GetChildren(_, _, _, _) = failwith "Unexpected"
                    member _.GetDescendants(_, _, _, _, _) = failwith "Unexpected"
                }

            use factory =
                TestSupport.createFactory
                    (Some(fun services ->
                        services.RemoveAll<IGraphRepository>() |> ignore
                        services.AddSingleton<IGraphRepository>(unavailableRepo) |> ignore))
                    []
                    None

            use client = factory.CreateClient()

            let payload =
                """{"query":"for $s in elements(\"Student\") return { id: $s.Id }","parameters":{}}"""

            use! response = client.PostAsync("/api/v1/query", TestSupport.jsonContent payload)
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode)
            Assert.True(response.Headers.Contains("Retry-After"))
            Assert.Equal("5", String.Join(",", response.Headers.GetValues("Retry-After")))
            Assert.True(response.Headers.Contains("X-Request-Id"))

            let! json = TestSupport.readJsonAsync response
            Assert.False(json.GetProperty("ok").GetBoolean())
            let diagnostic = json.GetProperty("diagnostics").EnumerateArray() |> Seq.exactlyOne
            Assert.Equal("MQ500", diagnostic.GetProperty("code").GetString())
            Assert.Equal(JsonValueKind.Null, diagnostic.GetProperty("start").ValueKind)
            Assert.Equal(JsonValueKind.Null, diagnostic.GetProperty("end").ValueKind)
        }

    [<Fact>]
    member _.PostQuery_UnhandledEngineFailure_Returns500WithOnlyCorrelationId() =
        task {
            let failingEngine =
                { new IMetaQueryEngine with
                    member _.Execute(_, _) =
                        Task.FromException<QueryResponseDto>(InvalidOperationException("secret-stack-detail"))
                }

            use factory =
                TestSupport.createFactory
                    (Some(fun services ->
                        services.RemoveAll<IMetaQueryEngine>() |> ignore
                        services.AddSingleton<IMetaQueryEngine>(failingEngine) |> ignore))
                    []
                    None

            use client = factory.CreateClient()

            let payload =
                """{"query":"for $s in elements(\"Student\") return { id: $s.Id }","parameters":{}}"""

            use! response = client.PostAsync("/api/v1/query", TestSupport.jsonContent payload)
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode)
            Assert.True(response.Headers.Contains("X-Request-Id"))

            let! raw = response.Content.ReadAsStringAsync()
            Assert.DoesNotContain("secret-stack-detail", raw)
            let json = JsonElement.Parse(raw)
            let properties = json.EnumerateObject() |> Seq.toArray
            let onlyProperty = Assert.Single properties
            Assert.Equal("correlationId", onlyProperty.Name)
            Assert.False(String.IsNullOrWhiteSpace(onlyProperty.Value.GetString()))
        }

    [<Fact>]
    member _.PostQuery_EngineReturnsMQ900_Returns500WithOnlyCorrelationId() =
        task {
            let mq900Engine =
                { new IMetaQueryEngine with
                    member _.Execute(_, _) =
                        Task.FromResult
                            {
                                Ok = false
                                CorrelationId = "corr-mq900"
                                Columns = [||]
                                Rows = [||]
                                Diagnostics =
                                    [|
                                        {
                                            Code = "MQ900"
                                            Severity = "error"
                                            Message = "Internal error."
                                            Start = null
                                            End = null
                                        }
                                    |]
                                TimingsMs =
                                    {
                                        TotalMs = 1m
                                        LexParseMs = 0m
                                        SemanticPlanMs = 0m
                                        ExecutionMs = 0m
                                    }
                            }
                }

            use factory =
                TestSupport.createFactory
                    (Some(fun services ->
                        services.RemoveAll<IMetaQueryEngine>() |> ignore
                        services.AddSingleton<IMetaQueryEngine>(mq900Engine) |> ignore))
                    []
                    None

            use client = factory.CreateClient()
            let payload = """{"query":"for $s in elements(\"Student\") return { id: $s.Id }"}"""

            use! response = client.PostAsync("/api/v1/query", TestSupport.jsonContent payload)
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode)
            let! json = TestSupport.readJsonAsync response
            let onlyProperty = json.EnumerateObject() |> Seq.exactlyOne
            Assert.Equal("correlationId", onlyProperty.Name)
            Assert.Equal("corr-mq900", onlyProperty.Value.GetString())
        }

    [<Fact>]
    member _.HealthLiveAndReady_ReturnExpectedStatuses() =
        task {
            use healthyFactory = TestSupport.createFactory None [] None
            use healthyClient = healthyFactory.CreateClient()

            use! liveResponse = healthyClient.GetAsync("/health/live")
            Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode)
            let! liveJson = TestSupport.readJsonAsync liveResponse
            Assert.Equal("live", liveJson.GetProperty("status").GetString())

            use! readyResponse = healthyClient.GetAsync("/health/ready")
            Assert.Equal(HttpStatusCode.OK, readyResponse.StatusCode)
            let! readyJson = TestSupport.readJsonAsync readyResponse
            Assert.Equal("ready", readyJson.GetProperty("status").GetString())
            Assert.Equal("ok", readyJson.GetProperty("repository").GetString())

            let brokenRepo =
                { new IGraphRepository with
                    member _.GetElementsByType(_, _, _) =
                        Task.FromResult(Error(ProviderTimeout "http://metagraph.local"))

                    member _.GetElementsByIds(_, _) = failwith "Unexpected"
                    member _.GetRelations(_, _, _, _, _) = failwith "Unexpected"
                    member _.GetChildren(_, _, _, _) = failwith "Unexpected"
                    member _.GetDescendants(_, _, _, _, _) = failwith "Unexpected"
                }

            use unhealthyFactory =
                TestSupport.createFactory
                    (Some(fun services ->
                        services.RemoveAll<IGraphRepository>() |> ignore
                        services.AddSingleton<IGraphRepository>(brokenRepo) |> ignore))
                    []
                    None

            use unhealthyClient = unhealthyFactory.CreateClient()
            use! unreadyResponse = unhealthyClient.GetAsync("/health/ready")
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unreadyResponse.StatusCode)
            Assert.True(unreadyResponse.Headers.Contains("Retry-After"))
            let! unreadyJson = TestSupport.readJsonAsync unreadyResponse
            Assert.Equal("unavailable", unreadyJson.GetProperty("status").GetString())
            Assert.Equal("unavailable", unreadyJson.GetProperty("repository").GetString())
        }

    [<Fact>]
    member _.GetExamples_LoadsTopLevelQueriesAndOptionalParams() =
        task {
            use factory = TestSupport.createFactory None [] None
            use client = factory.CreateClient()

            use! response = client.GetAsync("/api/v1/examples")
            Assert.Equal(HttpStatusCode.OK, response.StatusCode)
            let! json = TestSupport.readJsonAsync response
            Assert.Equal(JsonValueKind.Array, json.ValueKind)

            let items = json.EnumerateArray() |> Seq.toArray
            Assert.NotEmpty(items)

            let students =
                items
                |> Array.find (fun item -> item.GetProperty("id").GetString() = "students-course")

            Assert.False(String.IsNullOrWhiteSpace(students.GetProperty("title").GetString()))
            Assert.Contains("elements", students.GetProperty("query").GetString())
            Assert.Equal(0, students.GetProperty("parameters").EnumerateObject() |> Seq.length)

            let withParams =
                items
                |> Array.find (fun item -> item.GetProperty("id").GetString() = "err-mq400-non-scalar-param")

            Assert.Equal(JsonValueKind.Array, withParams.GetProperty("parameters").GetProperty("course").ValueKind)
        }

    [<Fact>]
    member _.StaticWwwroot_ServesDefaultIndexHtml() =
        task {
            let tempRoot =
                Path.Combine(Path.GetTempPath(), "mq-web-" + Guid.NewGuid().ToString("N"))

            Directory.CreateDirectory(tempRoot) |> ignore

            try
                File.WriteAllText(Path.Combine(tempRoot, "index.html"), "<html><body>MetaQuery</body></html>")
                use factory = TestSupport.createFactory None [] (Some tempRoot)
                use client = factory.CreateClient()

                use! response = client.GetAsync("/")
                Assert.Equal(HttpStatusCode.OK, response.StatusCode)
                let! html = response.Content.ReadAsStringAsync()
                Assert.Contains("MetaQuery", html)
            finally
                if Directory.Exists(tempRoot) then
                    Directory.Delete(tempRoot, true)
        }

    [<Fact>]
    member _.GeneratedOpenApiSpec_MatchesPinnedSnapshotContract() =
        task {
            let snapshotPath = TestSupport.openApiSnapshotPath ()

            Assert.True(
                File.Exists(snapshotPath),
                $"Missing OpenAPI snapshot at '{snapshotPath}'. Extract it from DOCS_REVISION before running tests."
            )

            let snapshot = JsonElement.Parse(File.ReadAllText(snapshotPath))

            use factory = TestSupport.createFactory None [] None
            use client = factory.CreateClient()
            use! response = client.GetAsync("/openapi/v1.json")
            Assert.Equal(HttpStatusCode.OK, response.StatusCode)

            let! generated = TestSupport.readJsonAsync response
            Assert.StartsWith("3.1.", generated.GetProperty("openapi").GetString())

            Assert.Equal(
                snapshot.GetProperty("info").GetProperty("title").GetString(),
                generated.GetProperty("info").GetProperty("title").GetString()
            )

            Assert.Equal(
                snapshot.GetProperty("info").GetProperty("version").GetString(),
                generated.GetProperty("info").GetProperty("version").GetString()
            )

            let generatedPaths = generated.GetProperty("paths")
            let snapshotPaths = snapshot.GetProperty("paths")

            for pathProperty in snapshotPaths.EnumerateObject() do
                if pathProperty.Name <> "/openapi/v1.json" then
                    let mutable actualPath = Unchecked.defaultof<JsonElement>

                    Assert.True(
                        generatedPaths.TryGetProperty(pathProperty.Name, &actualPath),
                        $"Generated OpenAPI is missing path '{pathProperty.Name}'."
                    )

                    for methodProperty in pathProperty.Value.EnumerateObject() do
                        let mutable actualOperation = Unchecked.defaultof<JsonElement>

                        Assert.True(
                            actualPath.TryGetProperty(methodProperty.Name, &actualOperation),
                            $"Generated OpenAPI is missing '{methodProperty.Name.ToUpperInvariant()} {pathProperty.Name}'."
                        )

                        let expectedResponses = methodProperty.Value.GetProperty("responses")
                        let actualResponses = actualOperation.GetProperty("responses")

                        for responseProperty in expectedResponses.EnumerateObject() do
                            let mutable actualResponse = Unchecked.defaultof<JsonElement>

                            Assert.True(
                                actualResponses.TryGetProperty(responseProperty.Name, &actualResponse),
                                $"Generated OpenAPI is missing status {responseProperty.Name} for {pathProperty.Name}."
                            )

                            if responseProperty.Name = "503" then
                                let mutable headers = Unchecked.defaultof<JsonElement>

                                Assert.True(
                                    actualResponse.TryGetProperty("headers", &headers)
                                    && headers.TryGetProperty("Retry-After", &headers),
                                    $"Generated OpenAPI 503 response for {pathProperty.Name} must declare Retry-After header."
                                )

            let generatedSchemas = generated.GetProperty("components").GetProperty("schemas")
            let snapshotSchemas = snapshot.GetProperty("components").GetProperty("schemas")

            for schemaName in
                [
                    "QueryRequestDto"
                    "PositionDto"
                    "DiagnosticDto"
                    "TimingsDto"
                    "QueryResponseDto"
                    "ExampleDto"
                    "HealthStatusDto"
                    "ProblemErrorDto"
                    "InternalErrorDto"
                ] do
                let mutable actualSchema = Unchecked.defaultof<JsonElement>

                Assert.True(
                    generatedSchemas.TryGetProperty(schemaName, &actualSchema),
                    $"Generated OpenAPI is missing schema '{schemaName}'."
                )

                let expectedProps =
                    snapshotSchemas.GetProperty(schemaName).GetProperty("properties").EnumerateObject()
                    |> Seq.map _.Name
                    |> Set.ofSeq

                let actualProps =
                    actualSchema.GetProperty("properties").EnumerateObject()
                    |> Seq.map _.Name
                    |> Set.ofSeq

                Assert.Equal<Set<string>>(expectedProps, actualProps)
        }

module QueryServiceContractTests =
    let private dummySnapshot = { Elements = Map.empty; Relations = [] }

    let private request query (entries: (string * string) list) =
        let parameters = Dictionary<string, JsonElement>()

        for key, rawJson in entries do
            parameters[key] <- JsonElement.Parse(rawJson)

        {
            Query = query
            Parameters = parameters
        }

    [<Fact>]
    let ExternalParameters_EnforceMQ307AndTreatExplicitNullAsPresent () =
        task {
            let engine =
                QueryService(InMemoryGraphRepository(dummySnapshot)) :> IMetaQueryEngine

            let declaredQuery =
                "declare variable $course external;\nfor $s in elements(\"Student\")\nwhere $s.Course = $course\nreturn { id: $s.Id }"

            let! missing = engine.Execute(request declaredQuery [], CancellationToken.None)
            Assert.False(missing.Ok)
            let missingDiag = Assert.Single missing.Diagnostics
            Assert.Equal("MQ307", missingDiag.Code)
            Assert.NotNull(missingDiag.Start)

            let! nullProvided =
                engine.Execute(request declaredQuery [ "course", "null" ], CancellationToken.None)

            Assert.True(nullProvided.Ok)
            Assert.Empty(nullProvided.Diagnostics)

            let! extraParam =
                engine.Execute(
                    request "for $s in elements(\"Student\") return { id: $s.Id }" [ "unused", "1" ],
                    CancellationToken.None
                )

            Assert.False(extraParam.Ok)
            let extraDiag = Assert.Single extraParam.Diagnostics
            Assert.Equal("MQ307", extraDiag.Code)
            Assert.Null(extraDiag.Start)
            Assert.Null(extraDiag.End)
        }

    [<Fact>]
    let MaxAstDepthExceeded_ReturnsMQ203 () =
        task {
            let engine =
                QueryService(InMemoryGraphRepository(dummySnapshot), { Limits.defaults with MaxAstDepth = 2 })
                :> IMetaQueryEngine

            let deepQuery =
                "for $s in elements(\"Student\") where (($s.Course + 1) + 2) > 0 return { id: $s.Id }"

            let! response = engine.Execute(request deepQuery [], CancellationToken.None)
            Assert.False(response.Ok)
            let diagnostic = Assert.Single response.Diagnostics
            Assert.Equal("MQ203", diagnostic.Code)
        }

    [<Fact>]
    let StorageLimitExceeded_MapsMaxDescendantDepthToMQ404AndOthersToMQ403 () =
        task {
            let makeEngine limitName =
                let repo =
                    { new IGraphRepository with
                        member _.GetElementsByType(_, _, _) =
                            Task.FromResult(Error(LimitExceeded(limitName, 32)))

                        member _.GetElementsByIds(_, _) = failwith "Unexpected"
                        member _.GetRelations(_, _, _, _, _) = failwith "Unexpected"
                        member _.GetChildren(_, _, _, _) = failwith "Unexpected"
                        member _.GetDescendants(_, _, _, _, _) = failwith "Unexpected"
                    }

                QueryService(repo) :> IMetaQueryEngine

            let query = "for $s in elements(\"Student\") return { id: $s.Id }"

            let! depthResponse =
                (makeEngine "MaxDescendantDepth").Execute(request query [], CancellationToken.None)

            Assert.False(depthResponse.Ok)
            Assert.Equal("MQ404", (Assert.Single depthResponse.Diagnostics).Code)

            let! rowsResponse =
                (makeEngine "PageLimit").Execute(request query [], CancellationToken.None)

            Assert.False(rowsResponse.Ok)
            Assert.Equal("MQ403", (Assert.Single rowsResponse.Diagnostics).Code)
        }

    [<Fact>]
    let TimeoutAndCancellation_DistinguishMQ405AndMQ406AndNeverLogRawQuery () =
        task {
            let messages = ResizeArray<string>()

            let logger =
                { new ILogger with
                    member _.BeginScope<'TState when 'TState: not null>(_state: 'TState) : IDisposable | null = null
                    member _.IsEnabled(_logLevel) = true

                    member _.Log<'TState>(_, _, state: 'TState, _, formatter) =
                        messages.Add(formatter.Invoke(state, null))
                }

            let throwingTimeoutRepo =
                { new IGraphRepository with
                    member _.GetElementsByType(_, _, ct) =
                        task {
                            do! Task.Delay(5000, ct)
                            return Ok(Array.empty :> IReadOnlyList<Element>)
                        }

                    member _.GetElementsByIds(_, _) = failwith "Unexpected"
                    member _.GetRelations(_, _, _, _, _) = failwith "Unexpected"
                    member _.GetChildren(_, _, _, _) = failwith "Unexpected"
                    member _.GetDescendants(_, _, _, _, _) = failwith "Unexpected"
                }

            let timedEngine =
                QueryService(
                    throwingTimeoutRepo,
                    { Limits.defaults with
                        ExecutionTimeoutSeconds = 1
                    },
                    logger
                )
                :> IMetaQueryEngine

            let secretQuery =
                "for $s in elements(\"Student\") where $s.Name = \"TOP_SECRET_QUERY\" return { id: $s.Id }"

            let! timedResponse =
                timedEngine.Execute(request secretQuery [], CancellationToken.None)

            Assert.False(timedResponse.Ok)
            Assert.Equal("MQ405", (Assert.Single timedResponse.Diagnostics).Code)

            use callerCts = new CancellationTokenSource()
            callerCts.Cancel()
            let! cancelledResponse = timedEngine.Execute(request secretQuery [], callerCts.Token)
            Assert.False(cancelledResponse.Ok)
            Assert.Equal("MQ406", (Assert.Single cancelledResponse.Diagnostics).Code)

            let crashingRepo =
                { new IGraphRepository with
                    member _.GetElementsByType(_, _, _) =
                        raise (InvalidOperationException("boom"))

                    member _.GetElementsByIds(_, _) = failwith "Unexpected"
                    member _.GetRelations(_, _, _, _, _) = failwith "Unexpected"
                    member _.GetChildren(_, _, _, _) = failwith "Unexpected"
                    member _.GetDescendants(_, _, _, _, _) = failwith "Unexpected"
                }

            let crashingEngine =
                QueryService(crashingRepo, Limits.defaults, logger) :> IMetaQueryEngine

            let! crashResponse =
                crashingEngine.Execute(request secretQuery [], CancellationToken.None)

            Assert.False(crashResponse.Ok)
            Assert.Equal("MQ900", (Assert.Single crashResponse.Diagnostics).Code)
            Assert.NotEmpty(messages)
            Assert.All(messages, fun msg -> Assert.DoesNotContain("TOP_SECRET_QUERY", msg))
        }
