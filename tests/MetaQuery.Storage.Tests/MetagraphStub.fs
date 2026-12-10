namespace MetaQuery.Storage.Tests

open System
open System.Net
open System.Net.Http
open System.Text
open System.Threading
open System.Threading.Tasks

[<RequireQualifiedAccess>]
type MetagraphStubEndpoint =
    | Health
    | Element of id: string
    | Subgraph of id: string
    | StructuredQuery

/// An HTTP handler for storage contract tests with per-request status, body and timing.
type MetagraphStub
    (respond: MetagraphStubEndpoint -> HttpRequestMessage -> CancellationToken -> Task<HttpResponseMessage>) =
    inherit HttpMessageHandler()

    override _.SendAsync(request, ct) =
        ct.ThrowIfCancellationRequested()

        let endpoint =
            match request.RequestUri with
            | null -> None
            | uri ->
                match request.Method, uri.AbsolutePath.Split('/') with
                | method, [| ""; "health" |] when method = HttpMethod.Get -> Some MetagraphStubEndpoint.Health
                | method, [| ""; "api"; "v1"; "elements"; id |] when method = HttpMethod.Get && id <> "" ->
                    Some(MetagraphStubEndpoint.Element(Uri.UnescapeDataString(id)))
                | method, [| ""; "api"; "v1"; "elements"; id; "subgraph" |] when method = HttpMethod.Get && id <> "" ->
                    Some(MetagraphStubEndpoint.Subgraph(Uri.UnescapeDataString(id)))
                | method, [| ""; "api"; "v1"; "query"; "structured" |] when method = HttpMethod.Post ->
                    Some MetagraphStubEndpoint.StructuredQuery
                | _ -> None

        match endpoint with
        | Some route -> respond route request ct
        | None -> Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotImplemented))

[<RequireQualifiedAccess>]
module MetagraphStub =
    let json status payload =
        new HttpResponseMessage(status, Content = new StringContent(payload, Encoding.UTF8, "application/json"))
