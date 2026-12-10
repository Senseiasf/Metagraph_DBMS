namespace MetaQuery_Storage_Tests

open System
open System.IO
open System.Net
open System.Net.Http
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open MetaQuery.Core
open MetaQuery.Storage.InMemory
open MetaQuery.Storage.Metagraph
open MetaQuery.Storage.Tests
open Xunit

module private HttpFixtures =
    let revision = 12UL

    let load name =
        let path = Path.Combine(__SOURCE_DIRECTORY__, "../../examples", name)

        match FixtureLoader.load path with
        | Ok fixture -> fixture
        | Error message -> failwith message

    let private idText (ElementId value) = value

    let private literal =
        function
        | BooleanValue value -> "bool", JsonSerializer.SerializeToElement value
        | IntegerValue value -> "int64", JsonSerializer.SerializeToElement value
        | DecimalValue value -> "decimal", JsonSerializer.SerializeToElement value
        | DateTimeValue value -> "dateTime", JsonSerializer.SerializeToElement value
        | StringValue value -> "string", JsonSerializer.SerializeToElement value
        | NullValue -> "string", JsonElement.Parse("null")

    let private link (relation: Relation) =
        let (RelationType kind) = relation.Type

        {|
            kind = kind
            fromId = idText relation.From
            toId = idText relation.To
            active = true
            revision = revision
        |}

    let respond fixture includeMetadata observe =
        let graph = fixture.Snapshot

        let ordered =
            fixture.ElementOrder |> List.map (fun id -> graph.Elements[id]) |> List.toArray

        let dto metadata (element: Element) =
            let (ElementType kind) = element.Type

            let attributes =
                element.Properties
                |> Seq.map (fun pair ->
                    let (PropertyName name) = pair.Key
                    let kind, value = literal pair.Value
                    name, {| dataType = kind; value = value |})
                |> dict

            let children =
                ordered
                |> Array.choose (fun candidate ->
                    if candidate.ParentId = Some element.Id then
                        Some(idText candidate.Id)
                    else
                        None)

            let links =
                graph.Relations
                |> List.filter (fun relation -> relation.From = element.Id || relation.To = element.Id)
                |> List.map link
                |> List.toArray

            let body =
                {|
                    id = idText element.Id
                    kind = "Atom"
                    ``type`` = kind
                    revision = revision
                    attributes = attributes
                |}

            if metadata then
                JsonSerializer.SerializeToElement(
                    {|
                        id = body.id
                        kind = body.kind
                        ``type`` = body.``type``
                        revision = revision
                        attributes = attributes
                        children = children
                        links = links
                    |}
                )
            else
                JsonSerializer.SerializeToElement body

        fun endpoint (request: HttpRequestMessage) ct ->
            task {
                match endpoint with
                | MetagraphStubEndpoint.Health ->
                    return
                        MetagraphStub.json
                            HttpStatusCode.OK
                            (JsonSerializer.Serialize
                                {|
                                    status = "Healthy"
                                    engine = "stub"
                                    headRevision = revision
                                |})
                | MetagraphStubEndpoint.Element id ->
                    let uri = nonNull request.RequestUri
                    Assert.Contains("revision=12", uri.Query)

                    return
                        match Map.tryFind (ElementId id) graph.Elements with
                        | Some element -> MetagraphStub.json HttpStatusCode.OK ((dto true element).GetRawText())
                        | None -> new HttpResponseMessage(HttpStatusCode.NotFound)
                | MetagraphStubEndpoint.StructuredQuery ->
                    let! body = (nonNull request.Content).ReadAsStringAsync(ct)
                    let query = JsonElement.Parse body

                    let selected =
                        match query.TryGetProperty("filters") with
                        | true, filters ->
                            let filter = filters.EnumerateArray() |> Seq.exactlyOne
                            Assert.Equal<string>("$id", filter.GetProperty("field").GetString() |> nonNull)
                            Assert.Equal<string>("in", filter.GetProperty("operator").GetString() |> nonNull)
                            let typed = filter.GetProperty("value")
                            Assert.Equal<string>("gepRef", typed.GetProperty("dataType").GetString() |> nonNull)

                            let ids =
                                typed.GetProperty("value").EnumerateArray()
                                |> Seq.map (fun value -> ElementId(nonNull (value.GetString())))
                                |> Seq.toArray

                            Assert.Equal(revision, query.GetProperty("revision").GetUInt64())
                            observe ids
                            ordered |> Array.filter (fun element -> Array.contains element.Id ids)
                        | false, _ ->
                            let kind = ElementType(nonNull (query.GetProperty("elementType").GetString()))
                            ordered |> Array.filter (fun element -> element.Type = kind)

                    let maximum = query.GetProperty("take").GetInt32()

                    let response =
                        {|
                            revision = revision
                            totalCount = selected.Length
                            elements = selected |> Array.truncate maximum |> Array.map (dto includeMetadata)
                        |}

                    return MetagraphStub.json HttpStatusCode.OK (JsonSerializer.Serialize response)
                | _ -> return new HttpResponseMessage(HttpStatusCode.NotImplemented)
            }

    let http handler =
        new HttpClient(handler, BaseAddress = Uri "http://storage.test/")

    let client http =
        MetagraphClient(http, TimeSpan.FromSeconds 5.0) :> IMetagraphClient

    let repository name =
        // The inherited tests own one repository per test instance.
        let handler = new MetagraphStub(respond (load name) true ignore)
        let client = client (http handler)
        MetagraphRepository(client) :> IGraphRepository

type MetagraphContract() =
    inherit RepositoryContract(HttpFixtures.repository)

    [<Fact>]
    member _.BatchIdReads_PinRevisionAndDeduplicateIds() =
        task {
            let batches = ResizeArray<ElementId array>()

            use handler =
                new MetagraphStub(HttpFixtures.respond (HttpFixtures.load "graph.fixture.json") true batches.Add)

            use http = HttpFixtures.http handler

            let repo =
                MetagraphRepository(HttpFixtures.client http, batchSize = 2) :> IGraphRepository

            let ids = [| ElementId "s-4"; ElementId "s-1"; ElementId "s-4"; ElementId "s-5" |]
            let! result = repo.GetElementsByIds(ids, CancellationToken.None)

            match result with
            | Ok elements ->
                Assert.Equal<ElementId list>(
                    [ ElementId "s-1"; ElementId "s-4"; ElementId "s-5" ],
                    elements |> Seq.map _.Id |> Seq.toList
                )

                Assert.Equal<int list>([ 2; 1 ], batches |> Seq.map Array.length |> Seq.toList)
            | Error error -> Assert.Fail(sprintf "Unexpected error: %A" error)
        }

    [<Fact>]
    member _.ChildrenCanReadMetadataFromElementEndpoint() =
        task {
            let fixture = HttpFixtures.load "graph.fixture.json"
            use handler = new MetagraphStub(HttpFixtures.respond fixture false ignore)
            use http = HttpFixtures.http handler
            let repo = MetagraphRepository(HttpFixtures.client http) :> IGraphRepository
            let root = ElementId "dep-1"

            let! result =
                repo.GetChildren([| root |], None, PageLimit 10, CancellationToken.None)

            match result with
            | Ok elements ->
                Assert.Equal(3, elements.Count)
                Assert.All(elements, fun element -> Assert.Equal<ElementId option>(Some root, element.ParentId))
            | Error error -> Assert.Fail(sprintf "Unexpected error: %A" error)
        }

    [<Theory>]
    [<InlineData(400)>]
    [<InlineData(503)>]
    [<InlineData(504)>]
    [<InlineData(200)>]
    member _.HttpErrorsMapToStorageErrors(status: int) =
        task {
            use handler =
                new MetagraphStub(fun _ _ _ -> Task.FromResult(MetagraphStub.json (enum<HttpStatusCode> status) "{}"))

            use http = HttpFixtures.http handler
            let repo = MetagraphRepository(HttpFixtures.client http) :> IGraphRepository

            let! result =
                repo.GetElementsByType(ElementType "Student", PageLimit 10, CancellationToken.None)

            match status, result with
            | 400, Error(ProviderRejected(400, _))
            | 503, Error(ProviderUnavailable _)
            | 504, Error(ProviderTimeout _)
            | 200, Error(InvalidProviderResponse _) -> ()
            | _ -> Assert.Fail(sprintf "Unexpected result: %A" result)
        }

    [<Theory>]
    [<InlineData("""{"revision":12,"totalCount":1,"elements":[]}""")>]
    [<InlineData("""{"revision":13,"totalCount":0,"elements":[]}""")>]
    member _.RejectsPartialOrInconsistentResponses(body: string) =
        task {
            use handler =
                new MetagraphStub(fun _ _ _ -> Task.FromResult(MetagraphStub.json HttpStatusCode.OK body))

            use http = HttpFixtures.http handler

            let repo =
                MetagraphRepository(HttpFixtures.client http, revision = 12UL) :> IGraphRepository

            let! result =
                repo.GetElementsByType(ElementType "Student", PageLimit 10, CancellationToken.None)

            match result with
            | Error(InvalidProviderResponse _) -> ()
            | _ -> Assert.Fail(sprintf "Unexpected result: %A" result)
        }

    [<Fact>]
    member _.CallerCancellationDoesNotBecomeProviderTimeout() =
        task {
            use cancellation = new CancellationTokenSource()

            use handler =
                new MetagraphStub(fun _ _ ct ->
                    task {
                        cancellation.Cancel()
                        ct.ThrowIfCancellationRequested()
                        return new HttpResponseMessage(HttpStatusCode.OK)
                    })

            use http = HttpFixtures.http handler
            let repo = MetagraphRepository(HttpFixtures.client http) :> IGraphRepository

            let! _ =
                Assert.ThrowsAnyAsync<OperationCanceledException>(
                    Func<Task>(fun () ->
                        repo.GetElementsByType(ElementType "Student", PageLimit 10, cancellation.Token) :> Task)
                )

            return ()
        }

    [<Fact>]
    member _.FallbackEscapesGepIdAndPreservesProviderErrors() =
        task {
            use handler =
                new MetagraphStub(fun endpoint request _ ->
                    let response =
                        match endpoint with
                        | MetagraphStubEndpoint.StructuredQuery ->
                            MetagraphStub.json
                                HttpStatusCode.OK
                                """
                                {"revision":12,"totalCount":1,"elements":[
                                    {"id":"Atom#42","kind":"Atom","type":"Node","revision":12,"attributes":{}}
                                ]}
                            """
                        | MetagraphStubEndpoint.Element "Atom#42" ->
                            let uri = nonNull request.RequestUri
                            Assert.EndsWith("Atom%2342", uri.AbsolutePath)
                            Assert.Contains("includeLinks=true", uri.Query)
                            Assert.Contains("revision=12", uri.Query)
                            MetagraphStub.json HttpStatusCode.ServiceUnavailable "{}"
                        | other -> failwithf "Unexpected request: %A" other

                    Task.FromResult response)

            use http = HttpFixtures.http handler

            let repo =
                MetagraphRepository(HttpFixtures.client http, revision = 12UL) :> IGraphRepository

            let! result =
                repo.GetRelations(
                    [| ElementId "Atom#42" |],
                    None,
                    Direction.Outgoing,
                    PageLimit 10,
                    CancellationToken.None
                )

            match result with
            | Error(ProviderUnavailable _) -> ()
            | _ -> Assert.Fail(sprintf "Unexpected result: %A" result)
        }

    [<Fact>]
    member _.NumericIdsAndTypedLiteralsKeepTheirPrecision() =
        task {
            let payload =
                """
                {"revision":12,"totalCount":1,"elements":[{
                    "id":18446744073709551615,"kind":"Atom","type":"Student","revision":12,
                    "attributes":{
                        "Owner":{"dataType":"gepRef","value":18446744073709551615},
                        "Count":{"dataType":"int64","value":9007199254740993},
                        "Score":{"dataType":"decimal","value":4.25},
                        "Active":{"dataType":"bool","value":true},
                        "Date":{"dataType":"dateTime","value":"2026-12-09T12:00:00+03:00"}
                    }
                }]}
            """

            use handler =
                new MetagraphStub(fun _ _ _ -> Task.FromResult(MetagraphStub.json HttpStatusCode.OK payload))

            use http = HttpFixtures.http handler
            let repo = MetagraphRepository(HttpFixtures.client http) :> IGraphRepository

            let! result =
                repo.GetElementsByType(ElementType "Student", PageLimit 10, CancellationToken.None)

            match result with
            | Ok elements ->
                let element = Assert.Single(elements)
                Assert.Equal<ElementId>(ElementId "18446744073709551615", element.Id)

                Assert.Equal<PropertyValue>(
                    StringValue "18446744073709551615",
                    element.Properties[PropertyName "Owner"]
                )

                Assert.Equal<PropertyValue>(IntegerValue 9007199254740993L, element.Properties[PropertyName "Count"])
                Assert.Equal<PropertyValue>(DecimalValue 4.25M, element.Properties[PropertyName "Score"])
                Assert.Equal<PropertyValue>(BooleanValue true, element.Properties[PropertyName "Active"])

                Assert.Equal<PropertyValue>(
                    DateTimeValue(DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero)),
                    element.Properties[PropertyName "Date"]
                )
            | Error error -> Assert.Fail(sprintf "Unexpected result: %A" error)
        }
