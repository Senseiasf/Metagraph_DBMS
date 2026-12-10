namespace MetaQuery_Api_Tests

open System
open System.Collections.Generic
open System.Diagnostics
open System.Diagnostics.Metrics
open System.IO
open System.Net
open System.Net.Http
open System.Security.Cryptography
open System.Text
open System.Text.Json
open System.Text.Json.Nodes
open System.Threading
open System.Threading.Tasks
open MetaQuery.Api
open MetaQuery.Application
open MetaQuery.Core
open MetaQuery.Storage.InMemory
open MetaQuery.Storage.Tests
open Microsoft.AspNetCore.Hosting
open Microsoft.AspNetCore.Mvc.Testing
open Microsoft.AspNetCore.TestHost
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.DependencyInjection.Extensions
open Microsoft.Extensions.Logging
open OpenTelemetry
open OpenTelemetry.Metrics
open OpenTelemetry.Trace
open Xunit

/// Keeps every formatted log line written through the host.
type CapturingLoggerFactory() =
    let messages = ResizeArray<string>()

    member _.Messages = messages

    interface ILoggerFactory with
        member _.CreateLogger(_) =
            { new ILogger with
                member _.BeginScope<'TState when 'TState: not null>(_state: 'TState) : IDisposable | null = null
                member _.IsEnabled(_) = true

                member _.Log<'TState>(_, _, state: 'TState, _, formatter) =
                    lock messages (fun () -> messages.Add(formatter.Invoke(state, null)))
            }

        member _.AddProvider(_) = ()
        member _.Dispose() = ()

module private TestSupport =
    let repoRoot () =
        Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "../.."))

    let fixturePath () =
        Path.Combine(repoRoot (), "examples", "graph.fixture.json")

    let examplesPath () =
        Path.Combine(repoRoot (), "examples", "queries")

    // The pinned REST contract. CI overwrites it with the revision named in DOCS_REVISION.
    let openApiSnapshotPath () =
        Path.Combine(repoRoot (), "tests", "MetaQuery.Api.Tests", "openapi.snapshot.json")

    // Working branches keep a second copy under docs/; it must not drift from the one tests use.
    let documentedSnapshotPath () =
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

    let requestIdHeader (value: string) (request: HttpRequestMessage) =
        request.Headers.Add("X-Request-Id", value)
        request

    // The identifier must be the same in the response header and in the response body.
    let assertCorrelated (expectedId: string) (response: HttpResponseMessage) =
        Assert.Equal(expectedId, response.Headers.GetValues("X-Request-Id") |> Seq.exactlyOne)

    let readJsonAsync (response: HttpResponseMessage) =
        task {
            let! raw = response.Content.ReadAsStringAsync()
            return JsonElement.Parse(raw)
        }

// The published document and the snapshot are compared as JSON. Three differences are not
// contract changes: the generator states its own patch version of OpenAPI 3.1; it does not write
// keywords that equal their default (`required: false`, `additionalProperties: true`,
// `default: {}`); and a `type` array is a set, so its order is free.
module private OpenApiComparison =
    let private withoutImpliedDefaults (document: JsonNode) =
        let rec visit (node: JsonNode) =
            match node with
            | :? JsonObject as jsonObject ->
                for name in jsonObject |> Seq.map (fun property -> property.Key) |> Seq.toArray do
                    match jsonObject[name] with
                    | null -> ()
                    | :? JsonValue as value when
                        name = "additionalProperties" && value.GetValueKind() = JsonValueKind.True
                        ->
                        jsonObject.Remove(name) |> ignore
                    | :? JsonValue as value when name = "required" && value.GetValueKind() = JsonValueKind.False ->
                        jsonObject.Remove(name) |> ignore
                    | :? JsonArray as types when name = "type" ->
                        let sorted =
                            types
                            |> Seq.choose (fun item ->
                                match item with
                                | null -> None
                                | text -> Some(text.GetValue<string>(), text))
                            |> Seq.sortBy fst
                            |> Seq.map snd
                            |> Seq.toArray

                        types.Clear()

                        for item in sorted do
                            types.Add(item) |> ignore

                        visit types
                    | _ when name = "default" -> jsonObject.Remove(name) |> ignore
                    | child -> visit child
            | :? JsonArray as array ->
                for item in array do
                    match item with
                    | null -> ()
                    | element -> visit element
            | _ -> ()

        visit document

    let normalize (document: JsonNode) =
        let clone = document.DeepClone()
        clone["openapi"] <- "3.1"
        withoutImpliedDefaults clone
        clone

    // Returns the path of the first difference, or None when the documents are equal.
    // JSON null is a value: it equals another JSON null and differs from anything else.
    let rec firstDifference (expected: JsonNode | null) (actual: JsonNode | null) (path: string) =
        match expected, actual with
        | null, null -> None
        | null, published -> Some $"{path}: missing in the snapshot, published {(nonNull published).ToJsonString()}"
        | fromSnapshot, null ->
            Some $"{path}: snapshot {fromSnapshot.ToJsonString()}, missing in the published document"
        | :? JsonObject as expectedObject, (:? JsonObject as actualObject) ->
            let names =
                Seq.append
                    (expectedObject |> Seq.map (fun property -> property.Key))
                    (actualObject |> Seq.map (fun property -> property.Key))
                |> Seq.distinct

            names
            |> Seq.sort
            |> Seq.tryPick (fun name ->
                match expectedObject.ContainsKey(name), actualObject.ContainsKey(name) with
                | true, false -> Some $"{path}.{name}: only in the snapshot"
                | false, _ -> Some $"{path}.{name}: only in the published document"
                | true, true -> firstDifference expectedObject[name] actualObject[name] $"{path}.{name}")
        | :? JsonArray as expectedArray, (:? JsonArray as actualArray) ->
            if expectedArray.Count <> actualArray.Count then
                Some
                    $"{path}: {expectedArray.Count} items in the snapshot, {actualArray.Count} in the published document"
            else
                Seq.zip expectedArray actualArray
                |> Seq.mapi (fun index (expectedItem, actualItem) -> index, expectedItem, actualItem)
                |> Seq.tryPick (fun (index, expectedItem, actualItem) ->
                    firstDifference expectedItem actualItem $"{path}[{index}]")
        | _ ->
            if JsonNode.DeepEquals(expected, actual) then
                None
            else
                Some
                    $"{path}: snapshot {(nonNull expected).ToJsonString()} / published {(nonNull actual).ToJsonString()}"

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
            TestSupport.assertCorrelated "req-test-200" response

            let! json = TestSupport.readJsonAsync response
            Assert.True(json.GetProperty("ok").GetBoolean())
            Assert.Equal("req-test-200", json.GetProperty("correlationId").GetString())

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

            use request =
                TestSupport.requestIdHeader "req-test-422" (new HttpRequestMessage(HttpMethod.Post, "/api/v1/query"))

            request.Content <- TestSupport.jsonContent payload
            use! response = client.SendAsync(request)
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode)
            TestSupport.assertCorrelated "req-test-422" response

            let! json = TestSupport.readJsonAsync response
            Assert.False(json.GetProperty("ok").GetBoolean())
            Assert.Equal("req-test-422", json.GetProperty("correlationId").GetString())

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
                use request =
                    TestSupport.requestIdHeader
                        "req-test-400"
                        (new HttpRequestMessage(HttpMethod.Post, "/api/v1/query"))

                request.Content <- TestSupport.jsonContent broken
                use! response = client.SendAsync(request)
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode)
                TestSupport.assertCorrelated "req-test-400" response

                let! json = TestSupport.readJsonAsync response
                Assert.Equal("req-test-400", json.GetProperty("correlationId").GetString())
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

            use request =
                TestSupport.requestIdHeader "req-test-413" (new HttpRequestMessage(HttpMethod.Post, "/api/v1/query"))

            request.Content <- TestSupport.jsonContent payload
            use! response = client.SendAsync(request)
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode)
            TestSupport.assertCorrelated "req-test-413" response

            let! json = TestSupport.readJsonAsync response
            Assert.Equal("req-test-413", json.GetProperty("correlationId").GetString())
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

            use request =
                TestSupport.requestIdHeader "req-test-503" (new HttpRequestMessage(HttpMethod.Post, "/api/v1/query"))

            request.Content <- TestSupport.jsonContent payload
            use! response = client.SendAsync(request)
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode)
            Assert.True(response.Headers.Contains("Retry-After"))
            Assert.Equal("5", String.Join(",", response.Headers.GetValues("Retry-After")))
            TestSupport.assertCorrelated "req-test-503" response

            let! json = TestSupport.readJsonAsync response
            Assert.False(json.GetProperty("ok").GetBoolean())
            Assert.Equal("req-test-503", json.GetProperty("correlationId").GetString())
            let diagnostic = json.GetProperty("diagnostics").EnumerateArray() |> Seq.exactlyOne
            Assert.Equal("MQ500", diagnostic.GetProperty("code").GetString())
            Assert.Equal(JsonValueKind.Null, diagnostic.GetProperty("start").ValueKind)
            Assert.Equal(JsonValueKind.Null, diagnostic.GetProperty("end").ValueKind)
        }

    [<Fact>]
    member _.PostQuery_UnhandledEngineFailure_Returns500WithOnlyCorrelationId() =
        task {
            let failingEngine =
                { new ICorrelatedMetaQueryEngine with
                    member _.Execute(_, _, _) =
                        Task.FromException<QueryResponseDto>(InvalidOperationException("secret-stack-detail"))
                }

            use factory =
                TestSupport.createFactory
                    (Some(fun services ->
                        services.RemoveAll<ICorrelatedMetaQueryEngine>() |> ignore
                        services.AddSingleton<ICorrelatedMetaQueryEngine>(failingEngine) |> ignore))
                    []
                    None

            use client = factory.CreateClient()

            let payload =
                """{"query":"for $s in elements(\"Student\") return { id: $s.Id }","parameters":{}}"""

            use request =
                TestSupport.requestIdHeader "req-test-500" (new HttpRequestMessage(HttpMethod.Post, "/api/v1/query"))

            request.Content <- TestSupport.jsonContent payload
            use! response = client.SendAsync(request)
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode)
            TestSupport.assertCorrelated "req-test-500" response

            let! raw = response.Content.ReadAsStringAsync()
            Assert.DoesNotContain("secret-stack-detail", raw)
            let json = JsonElement.Parse(raw)
            let onlyProperty = json.EnumerateObject() |> Seq.exactlyOne
            Assert.Equal("correlationId", onlyProperty.Name)
            Assert.Equal("req-test-500", onlyProperty.Value.GetString())
        }

    [<Fact>]
    member _.PostQuery_EngineReturnsMQ900_Returns500WithOnlyCorrelationId() =
        task {
            let mq900Engine =
                { new ICorrelatedMetaQueryEngine with
                    member _.Execute(_, correlationId, _) =
                        Task.FromResult
                            {
                                Ok = false
                                CorrelationId = correlationId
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
                        services.RemoveAll<ICorrelatedMetaQueryEngine>() |> ignore
                        services.AddSingleton<ICorrelatedMetaQueryEngine>(mq900Engine) |> ignore))
                    []
                    None

            use client = factory.CreateClient()
            let payload = """{"query":"for $s in elements(\"Student\") return { id: $s.Id }"}"""

            use request =
                TestSupport.requestIdHeader "req-test-mq900" (new HttpRequestMessage(HttpMethod.Post, "/api/v1/query"))

            request.Content <- TestSupport.jsonContent payload
            use! response = client.SendAsync(request)
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode)
            TestSupport.assertCorrelated "req-test-mq900" response

            let! json = TestSupport.readJsonAsync response
            let onlyProperty = json.EnumerateObject() |> Seq.exactlyOne
            Assert.Equal("correlationId", onlyProperty.Name)
            Assert.Equal("req-test-mq900", onlyProperty.Value.GetString())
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

            use request =
                TestSupport.requestIdHeader "req-examples" (new HttpRequestMessage(HttpMethod.Get, "/api/v1/examples"))

            use! response = client.SendAsync(request)
            Assert.Equal(HttpStatusCode.OK, response.StatusCode)
            TestSupport.assertCorrelated "req-examples" response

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
    member _.PublishedOpenApiSpec_MatchesPinnedSnapshot() =
        task {
            let snapshotPath = TestSupport.openApiSnapshotPath ()

            Assert.True(File.Exists(snapshotPath), $"Missing the OpenAPI contract snapshot at '{snapshotPath}'.")

            use factory = TestSupport.createFactory None [] None
            use client = factory.CreateClient()
            use! response = client.GetAsync("/openapi/v1.json")
            Assert.Equal(HttpStatusCode.OK, response.StatusCode)
            let! raw = response.Content.ReadAsStringAsync()
            let published = nonNull (JsonNode.Parse(raw))

            Assert.StartsWith("3.1.", (nonNull published["openapi"]).GetValue<string>())

            let snapshot = nonNull (JsonNode.Parse(File.ReadAllText(snapshotPath)))

            let difference =
                OpenApiComparison.firstDifference
                    (OpenApiComparison.normalize snapshot)
                    (OpenApiComparison.normalize published)
                    "$"

            Assert.True(Option.isNone difference, $"Published OpenAPI differs from the pinned snapshot: {difference}")
        }

    [<Fact>]
    member _.ContractSnapshot_EqualsTheDocumentedCopyWhenOneExists() =
        let documented = TestSupport.documentedSnapshotPath ()

        // The release branch carries the contract inside the tests only.
        if File.Exists(documented) then
            Assert.Equal(File.ReadAllText(TestSupport.openApiSnapshotPath ()), File.ReadAllText(documented))

    [<Fact>]
    member _.PostQuery_MalformedRequestId_IsReplacedByServerIssuedId() =
        task {
            use factory = TestSupport.createFactory None [] None
            use client = factory.CreateClient()

            let payload =
                """{"query":"for $s in elements(\"Student\") return { id: $s.Id }","parameters":{}}"""

            // One character longer than the contract allows, and an empty identifier.
            for malformed in [ String('x', 129); "   " ] do
                let message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/query")
                use request = TestSupport.requestIdHeader malformed message

                request.Content <- TestSupport.jsonContent payload
                use! response = client.SendAsync(request)
                Assert.Equal(HttpStatusCode.OK, response.StatusCode)

                let issued = response.Headers.GetValues("X-Request-Id") |> Seq.exactlyOne
                Assert.True(issued <> malformed.Trim())
                Assert.InRange(issued.Length, 1, 128)
                let! json = TestSupport.readJsonAsync response
                Assert.Equal(issued, json.GetProperty("correlationId").GetString())
        }

    [<Fact>]
    member _.RequestLog_UsesRequestIdHashAndTimingsNeverTheQuery() =
        task {
            use logs = new CapturingLoggerFactory()

            use factory =
                TestSupport.createFactory
                    (Some(fun services ->
                        services.RemoveAll<ILoggerFactory>() |> ignore
                        services.AddSingleton<ILoggerFactory>(logs) |> ignore))
                    []
                    None

            use client = factory.CreateClient()

            let query =
                "for $s in elements(\"Student\") where $s.Name = \"TOP_SECRET_QUERY\" return { id: $s.Id }"

            let payload = JsonSerializer.Serialize({| query = query; parameters = {| |} |})

            let message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/query")
            use request = TestSupport.requestIdHeader "req-log-001" message

            request.Content <- TestSupport.jsonContent payload
            use! response = client.SendAsync(request)
            Assert.Equal(HttpStatusCode.OK, response.StatusCode)

            let expectedHash =
                SHA256.HashData(Encoding.UTF8.GetBytes(query)) |> Convert.ToHexString

            let engineLine =
                logs.Messages
                |> Seq.filter (fun line -> line.Contains("MetaQuery request completed."))
                |> Seq.exactlyOne

            Assert.Contains("CorrelationId=req-log-001", engineLine)
            Assert.Contains($"QuerySha256={expectedHash}", engineLine)
            Assert.Contains($"QueryLength={query.Length}", engineLine)
            Assert.Contains("Outcome=ok", engineLine)
            Assert.Contains("DiagnosticCode=OK", engineLine)
            Assert.Contains("TotalMs=", engineLine)
            Assert.All(logs.Messages, fun line -> Assert.DoesNotContain("TOP_SECRET_QUERY", line))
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

/// The `Metagraph` provider, with a stub standing in for the storage HTTP API.
type MetagraphProviderTests() =
    let students =
        """{"revision":12,"totalCount":2,"elements":[
{"id":"s-1","kind":"Atom","type":"Student","revision":12,"attributes":{"Name":{"dataType":"string","value":"Иванов"},"Course":{"dataType":"int64","value":2}}},
{"id":"s-2","kind":"Atom","type":"Student","revision":12,"attributes":{"Name":{"dataType":"string","value":"Петров"},"Course":{"dataType":"int64","value":1}}}]}"""

    let noElements = """{"revision":12,"totalCount":0,"elements":[]}"""

    let queryPayload =
        """{"query":"for $s in elements(\"Student\") return { id: $s.Id, name: $s.Name }","parameters":{}}"""

    // Answers the structured query, or fails every read with 503.
    let respond (isHealthy: bool) (endpoint: MetagraphStubEndpoint) (request: HttpRequestMessage) _ =
        match endpoint with
        | MetagraphStubEndpoint.StructuredQuery when not isHealthy ->
            Task.FromResult(MetagraphStub.json HttpStatusCode.ServiceUnavailable "{}")
        | MetagraphStubEndpoint.StructuredQuery ->
            let body = (nonNull request.Content).ReadAsStringAsync().GetAwaiter().GetResult()
            let query = JsonElement.Parse(body)

            let payload =
                if Option.ofObj (query.GetProperty("elementType").GetString()) = Some "Student" then
                    students
                else
                    noElements

            Task.FromResult(MetagraphStub.json HttpStatusCode.OK payload)
        | _ -> Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotImplemented))

    let metagraph = [ "MetaQuery:Storage:Provider", "Metagraph" ]

    let createFactory (isHealthy: bool) (overrides: (string * string) list) =
        TestSupport.createFactory
            (Some(fun services ->
                // The named client keeps its resilience pipeline; only the transport is replaced.
                let stub = new MetagraphStub(respond isHealthy)

                services
                    .AddHttpClient("MetaQuery.Metagraph")
                    .ConfigurePrimaryHttpMessageHandler(fun () -> stub :> HttpMessageHandler)
                |> ignore))
            overrides
            None

    [<Fact>]
    member _.MetagraphProvider_ServesQueriesAndReadinessFromStorage() =
        task {
            let overrides = metagraph @ [ "MetaQuery:Storage:BaseUrl", "http://metagraph.stub" ]
            let factory = createFactory true overrides

            use factory = factory
            use client = factory.CreateClient()

            use! response =
                client.PostAsync("/api/v1/query", TestSupport.jsonContent queryPayload)

            Assert.Equal(HttpStatusCode.OK, response.StatusCode)
            let! json = TestSupport.readJsonAsync response
            Assert.True(json.GetProperty("ok").GetBoolean())

            let rows =
                json.GetProperty("rows").EnumerateArray()
                |> Seq.map (fun row ->
                    row.EnumerateArray()
                    |> Seq.map (fun cell -> cell.GetString() |> Option.ofObj |> Option.defaultValue "")
                    |> Seq.toArray)
                |> Seq.toArray

            Assert.Equal<string array array>([| [| "s-1"; "Иванов" |]; [| "s-2"; "Петров" |] |], rows)

            use! ready = client.GetAsync("/health/ready")
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode)
            let! readyJson = TestSupport.readJsonAsync ready
            Assert.Equal("ready", readyJson.GetProperty("status").GetString())
            Assert.Equal("ok", readyJson.GetProperty("repository").GetString())
        }

    [<Fact>]
    member _.MetagraphProvider_UnavailableStorage_Returns503WithRetryAfter() =
        task {
            let overrides = metagraph @ [ "MetaQuery:Storage:BaseUrl", "http://metagraph.stub" ]
            let factory = createFactory false overrides

            use factory = factory
            use client = factory.CreateClient()

            let message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/query")
            use request = TestSupport.requestIdHeader "req-metagraph-503" message
            request.Content <- TestSupport.jsonContent queryPayload
            use! response = client.SendAsync(request)
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode)
            Assert.Equal("5", String.Join(",", response.Headers.GetValues("Retry-After")))
            TestSupport.assertCorrelated "req-metagraph-503" response

            let! json = TestSupport.readJsonAsync response
            Assert.False(json.GetProperty("ok").GetBoolean())
            let diagnostic = json.GetProperty("diagnostics").EnumerateArray() |> Seq.exactlyOne
            Assert.Equal("MQ500", diagnostic.GetProperty("code").GetString())

            use! ready = client.GetAsync("/health/ready")
            Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode)
            Assert.True(ready.Headers.Contains("Retry-After"))
        }

    [<Fact>]
    member _.InvalidStorageSettings_FailAtStartup() =
        task {
            // Metagraph without an address, with a malformed or non-HTTP address, or an unknown provider.
            let cases =
                [
                    metagraph, "MetaQuery:Storage:BaseUrl is required"
                    (metagraph @ [ "MetaQuery:Storage:BaseUrl", "not-a-url" ]), "Invalid MetaQuery:Storage:BaseUrl"
                    (metagraph @ [ "MetaQuery:Storage:BaseUrl", "ftp://metagraph.stub" ]),
                    "Invalid MetaQuery:Storage:BaseUrl"
                    [ "MetaQuery:Storage:Provider", "Oracle" ], "Unsupported MetaQuery:Storage:Provider"
                ]

            for overrides, expectedMessage in cases do
                let factory = TestSupport.createFactory None overrides None

                use factory = factory

                let error = Assert.ThrowsAny<Exception>(fun () -> factory.CreateClient() |> ignore)

                Assert.Contains(expectedMessage, error.ToString())
        }

type TelemetryTests() =
    let request query =
        {
            Query = query
            Parameters = Dictionary<string, JsonElement>()
        }

    [<Fact>]
    member _.Engine_CountsOutcomesTimesStagesAndTracesWithoutQueryText() =
        task {
            let meterName = "MetaQuery.Test." + Guid.NewGuid().ToString("N")
            let sourceName = "MetaQuery.Test." + Guid.NewGuid().ToString("N")
            let instruments = Instrumentation(meterName, sourceName)

            let counts = ResizeArray<string * string * int64>()
            let durations = ResizeArray<string * float>()

            use meterListener = new MeterListener()

            meterListener.InstrumentPublished <-
                Action<Instrument, MeterListener>(fun instrument listener ->
                    if instrument.Meter.Name = meterName then
                        listener.EnableMeasurementEvents(instrument))

            // The callbacks receive a read-only span of tags; it is read in place because a
            // span cannot be passed into a closure.
            let tagText (pair: KeyValuePair<string, obj | null>) =
                match pair.Value with
                | null -> ""
                | value -> value.ToString() |> Option.ofObj |> Option.defaultValue ""

            meterListener.SetMeasurementEventCallback<int64>(fun instrument (measurement: int64) tags _ ->
                let mutable outcome = ""
                let mutable code = ""

                for index in 0 .. tags.Length - 1 do
                    let pair = tags[index]

                    if pair.Key = "metaquery.outcome" then
                        outcome <- tagText pair

                    if pair.Key = "metaquery.code" then
                        code <- tagText pair

                lock counts (fun () -> counts.Add((instrument.Name, $"{outcome}/{code}", measurement))))

            meterListener.SetMeasurementEventCallback<double>(fun instrument (measurement: float) tags _ ->
                let mutable stage = ""

                for index in 0 .. tags.Length - 1 do
                    let pair = tags[index]

                    if pair.Key = "metaquery.stage" then
                        stage <- tagText pair

                lock durations (fun () -> durations.Add((stage, measurement))))

            meterListener.Start()

            let activities = ResizeArray<Activity>()

            use activityListener = new ActivityListener()

            activityListener.ShouldListenTo <- Func<ActivitySource, bool>(fun source -> source.Name = sourceName)

            activityListener.Sample <-
                fun (_: byref<ActivityCreationOptions<ActivityContext>>) ->
                    System.Diagnostics.ActivitySamplingResult.AllDataAndRecorded

            activityListener.ActivityStopped <- Action<Activity>(fun activity -> activities.Add(activity))
            ActivitySource.AddActivityListener(activityListener)

            let fixturePath = TestSupport.fixturePath ()

            let graph =
                match FixtureLoader.load fixturePath with
                | Ok fixture -> fixture
                | Error message -> failwith message

            let secret =
                "for $s in elements(\"Student\") where $s.Name = \"TOP_SECRET_QUERY\" return { id: $s.Id }"

            use logs = new CapturingLoggerFactory()
            let logger = (logs :> ILoggerFactory).CreateLogger("test")

            let engine repository =
                QueryService(repository, Limits.defaults, logger, instruments) :> ICorrelatedMetaQueryEngine

            let! ok =
                (engine (InMemoryGraphRepository(graph))).Execute(request secret, "corr-ok", CancellationToken.None)

            Assert.True(ok.Ok)

            let! semantic =
                (engine (InMemoryGraphRepository(graph)))
                    .Execute(
                        request "for $s in elements(\"Student\") where $c = 1 return { id: $s.Id }",
                        "corr-mq300",
                        CancellationToken.None
                    )

            Assert.Equal("MQ300", (Assert.Single semantic.Diagnostics).Code)

            let crashing =
                { new IGraphRepository with
                    member _.GetElementsByType(_, _, _) =
                        raise (InvalidOperationException("boom TOP_SECRET_QUERY"))

                    member _.GetElementsByIds(_, _) = failwith "Unexpected"
                    member _.GetRelations(_, _, _, _, _) = failwith "Unexpected"
                    member _.GetChildren(_, _, _, _) = failwith "Unexpected"
                    member _.GetDescendants(_, _, _, _, _) = failwith "Unexpected"
                }

            let! internalError =
                (engine crashing).Execute(request secret, "corr-mq900", CancellationToken.None)

            Assert.Equal("MQ900", (Assert.Single internalError.Diagnostics).Code)

            // One count per request, labelled by outcome and code.
            let counted =
                lock counts (fun () -> List.ofSeq counts)
                |> List.map (fun (name, label, measurement) -> name, label, measurement)
                |> List.sortBy (fun (_, label, _) -> label)

            Assert.Equal<string * string * int64>(
                [|
                    "metaquery.requests", "internal_error/MQ900", 1L
                    "metaquery.requests", "ok/OK", 1L
                    "metaquery.requests", "query_error/MQ300", 1L
                |],
                List.toArray counted
            )

            // Every request reports its own duration and the duration of each stage.
            let timed = lock durations (fun () -> List.ofSeq durations)

            Assert.Equal(12, timed.Length)

            for stage in [ "total"; "lex_parse"; "semantic_plan"; "execution" ] do
                Assert.Equal(3, timed |> List.filter (fun (name, _) -> name = stage) |> List.length)

            Assert.All(timed, fun (_, elapsed) -> Assert.True(elapsed >= 0.0))

            // One span per request, tied to the correlation id and cleared of the query text.
            let traced = lock activities (fun () -> List.ofSeq activities)

            let tag (activity: Activity) (name: string) =
                match activity.GetTagItem(name) with
                | null -> ""
                | value -> value.ToString() |> Option.ofObj |> Option.defaultValue ""

            Assert.Equal<string list>(
                [ "corr-mq300"; "corr-mq900"; "corr-ok" ],
                traced
                |> List.map (fun activity -> tag activity "metaquery.correlation_id")
                |> List.sort
            )

            let failed =
                traced |> List.find (fun activity -> tag activity "metaquery.code" = "MQ900")

            Assert.Equal("internal_error", tag failed "metaquery.outcome")
            Assert.Equal(ActivityStatusCode.Error, failed.Status)

            // The log carries the identifier, the hash and the timings, never the query text.
            let engineLine =
                logs.Messages
                |> Seq.filter (fun line -> line.Contains("CorrelationId=corr-mq900"))
                |> Seq.exactlyOne

            Assert.Contains("Outcome=internal_error", engineLine)
            Assert.Contains("ExceptionType=System.InvalidOperationException", engineLine)
            Assert.All(logs.Messages, fun line -> Assert.DoesNotContain("TOP_SECRET_QUERY", line))
        }

    [<Fact>]
    member _.Host_RegistersTelemetrySdk() =
        task {
            let factory = TestSupport.createFactory None [] None
            use factory = factory
            factory.CreateClient() |> ignore

            Assert.NotNull(factory.Services.GetService<MeterProvider>())
            Assert.NotNull(factory.Services.GetService<TracerProvider>())
        }

    [<Fact>]
    member _.OtlpEndpoint_IsOffByDefaultAndReadFromSettings() =
        let configuration value =
            let settings = Dictionary<string, string | null>()
            settings["MetaQuery:Telemetry:OtlpEndpoint"] <- value
            ConfigurationBuilder().AddInMemoryCollection(settings).Build()

        Assert.Equal(None, Telemetry.otlpEndpoint (configuration " "))

        Assert.Equal(
            Some(Uri "http://collector.test:4318"),
            Telemetry.otlpEndpoint (configuration " http://collector.test:4318 ")
        )

        let error =
            Assert.Throws<InvalidOperationException>(fun () ->
                Telemetry.otlpEndpoint (configuration "collector") |> ignore)

        Assert.Contains("MetaQuery:Telemetry:OtlpEndpoint", error.Message)

    [<Fact>]
    member _.Registration_WithCollector_BuildsProviders() =
        let services = ServiceCollection()
        Telemetry.register services (Some(Uri "http://collector.test:4318"))

        use provider = services.BuildServiceProvider()
        Assert.NotNull(provider.GetService<MeterProvider>())
        Assert.NotNull(provider.GetService<TracerProvider>())
