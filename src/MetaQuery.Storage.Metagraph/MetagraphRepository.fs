namespace MetaQuery.Storage.Metagraph

open System
open System.Collections.Generic
open System.Globalization
open System.Text.Json
open System.Threading
open System.Xml
open MetaQuery.Core

exception private RepositoryFailure of StorageError

/// Adapts the storage read client to the MetaQuery graph port.
type MetagraphRepository(client: IMetagraphClient, ?revision: uint64, ?batchSize: int) =
    let structuredEndpoint = "/api/v1/query/structured"
    let elementEndpoint = "/api/v1/elements/{id}"
    let batchSize = defaultArg batchSize 200

    do
        if batchSize <= 0 then
            invalidArg (nameof batchSize) "Batch size must be positive."

    let fail error = raise (RepositoryFailure error)

    let invalid endpoint message =
        fail (InvalidProviderResponse(endpoint, message))

    let read (ct: CancellationToken) (request: Threading.Tasks.Task<Result<'T, MetagraphClientError>>) =
        task {
            let! result = request.WaitAsync(ct)
            ct.ThrowIfCancellationRequested()

            return
                match result with
                | Ok value -> value
                | Error(MetagraphClientError.Unavailable(endpoint, cause)) ->
                    fail (ProviderUnavailable(endpoint, cause))
                | Error(MetagraphClientError.Timeout endpoint) -> fail (ProviderTimeout endpoint)
                | Error(MetagraphClientError.Rejected(status, endpoint)) -> fail (ProviderRejected(status, endpoint))
                | Error(MetagraphClientError.InvalidResponse(endpoint, message)) -> invalid endpoint message
        }

    let run (ct: CancellationToken) operation : StorageResult<'T> =
        task {
            ct.ThrowIfCancellationRequested()

            try
                let! (items: 'T array) = operation ()
                ct.ThrowIfCancellationRequested()
                return Ok(items :> IReadOnlyList<'T>)
            with RepositoryFailure error ->
                return Error error
        }

    let pageLimit (PageLimit maximum) =
        if maximum <= 0 then
            fail (LimitExceeded("PageLimit", maximum))

        maximum

    let enforce maximum count =
        if count > maximum then
            fail (LimitExceeded("PageLimit", maximum))

    let idOf (gep: GepId) = ElementId gep.Value

    let toGepId (ElementId id) =
        match GepId.TryCreate id with
        | Some gep -> gep
        | None -> fail (ProviderRejected(400, "Invalid GEP identifier."))

    let snapshot ct =
        task {
            match revision with
            | Some value -> return value
            | None ->
                let! health = read ct (client.GetHealth ct)
                return health.HeadRevision
        }

    let nullableRevision =
        function
        | Some value -> Nullable value
        | None -> Nullable()

    let arrayOrEmpty (items: 'T array | null) =
        match items with
        | null -> [||]
        | values -> values

    let typedLiteral endpoint (literal: TypedLiteralDto) =
        let value = literal.Value

        try
            match literal.DataType with
            | "bool" -> BooleanValue(value.GetBoolean())
            | "int64" -> IntegerValue(value.GetInt64())
            | "decimal"
            | "float64" -> DecimalValue(value.GetDecimal())
            | "dateTime" ->
                match value.GetString() with
                | null -> invalid endpoint "Expected a dateTime value."
                | text when text.Contains('T') -> DateTimeValue(XmlConvert.ToDateTimeOffset text)
                | _ -> invalid endpoint "Expected an ISO 8601 timestamp."
            | "gepRef" when value.ValueKind = JsonValueKind.Number ->
                StringValue(value.GetUInt64().ToString(CultureInfo.InvariantCulture))
            | "string"
            | "bytes"
            | "date"
            | "time"
            | "duration"
            | "guid"
            | "gepRef" ->
                match value.GetString() with
                | null when literal.DataType = "string" -> NullValue
                | null -> invalid endpoint "Expected a textual literal."
                | text -> StringValue text
            | kind -> invalid endpoint $"Unsupported provider literal type '{kind}'."
        with
        | :? InvalidOperationException
        | :? FormatException
        | :? OverflowException -> invalid endpoint $"Invalid value for provider literal type '{literal.DataType}'."

    let element endpoint parent (dto: MetagraphElementDto) : Element =
        let id = idOf dto.Id

        let declaredParent =
            dto.Links
            |> arrayOrEmpty
            |> Array.choose (fun link ->
                if link.Active && link.Kind = "Contains" && idOf link.ToId = id then
                    Some(idOf link.FromId)
                else
                    None)
            |> Array.distinct

        let parent =
            match parent, declaredParent with
            | _, [||] -> parent
            | None, [| only |] -> Some only
            | Some expected, [| only |] when expected = only -> parent
            | _ -> invalid endpoint "Element has conflicting containment parents."

        {
            Id = id
            Type = ElementType dto.Type
            ParentId = parent
            Properties =
                dto.Attributes
                |> Seq.map (fun pair -> PropertyName pair.Key, typedLiteral endpoint pair.Value)
                |> Map.ofSeq
        }

    let relation (link: LinkDto) : Relation =
        let fromId, toId = idOf link.FromId, idOf link.ToId

        let ports =
            [ "sourcePort", link.SourcePort; "targetPort", link.TargetPort ]
            |> List.choose (function
                | _, null -> None
                | name, value -> Some(PropertyName name, StringValue value))
            |> Map.ofList

        // LinkDto has no ID. Length prefixes keep field boundaries unambiguous.
        let identity =
            [|
                Some link.Kind
                Some link.FromId.Value
                Some link.ToId.Value
                Option.ofObj link.SourcePort
                Option.ofObj link.TargetPort
            |]
            |> Array.map (function
                | None -> "-"
                | Some text -> text.Length.ToString(CultureInfo.InvariantCulture) + ":" + text)
            |> String.concat ""

        {
            Id = RelationId identity
            Type = RelationType link.Kind
            From = fromId
            To = toId
            Properties = ports
        }

    let query request ct =
        task {
            let! response = read ct (client.Query(request, ct))

            if request.Revision.HasValue && request.Revision.Value <> response.Revision then
                invalid structuredEndpoint "Response revision differs from the requested snapshot."

            return response
        }

    let completeElements (response: StructuredQueryResponse) =
        let rows = arrayOrEmpty response.Elements

        if rows.Length <> response.TotalCount then
            invalid structuredEndpoint "The provider returned an incomplete element page."

        let seen = HashSet<ElementId>()

        for row in rows do
            if not (seen.Add(idOf row.Id)) then
                invalid structuredEndpoint "The provider returned duplicate element IDs."

        rows

    let readIds (ids: GepId array) atRevision ct =
        task {
            let output = ResizeArray<MetagraphElementDto>()

            for batch in Array.chunkBySize batchSize ids do
                let filter =
                    {
                        Field = "$id"
                        Operator = "in"
                        Value =
                            {
                                DataType = "gepRef"
                                Value = JsonSerializer.SerializeToElement(batch |> Array.map _.Value)
                            }
                    }

                let! response =
                    query
                        { StructuredQueryRequest.Empty with
                            Filters = [| filter |]
                            Take = Nullable batch.Length
                            Revision = Nullable atRevision
                        }
                        ct

                let selected = batch |> Seq.map idOf |> Set.ofSeq

                for row in completeElements response do
                    if not (Set.contains (idOf row.Id) selected) then
                        invalid structuredEndpoint "The provider returned an element outside the ID filter."

                    output.Add row

            return output.ToArray()
        }

    let unique (ct: CancellationToken) (ids: seq<ElementId>) =
        ids
        |> Seq.map (fun id ->
            ct.ThrowIfCancellationRequested()
            id)
        |> Seq.distinct
        |> Seq.map toGepId
        |> Seq.toArray

    let readRoots (ids: GepId array) atRevision includeChildren includeLinks ct =
        task {
            let! rows = readIds ids atRevision ct
            let output = ResizeArray<MetagraphElementDto>()

            for row in rows do
                if (includeChildren && isNull row.Children) || (includeLinks && isNull row.Links) then
                    // Structured queries may omit navigation metadata. The element read explicitly requests it.
                    let! expanded =
                        read ct (client.GetElement(row.Id, Some atRevision, includeChildren, includeLinks, ct))

                    match expanded with
                    | Some dto when dto.Id = row.Id -> output.Add dto
                    | _ -> invalid elementEndpoint "An element from the snapshot could not be read by ID."
                else
                    output.Add row

            return output.ToArray()
        }

    let childReferences (ct: CancellationToken) (roots: MetagraphElementDto array) =
        let parents = Dictionary<ElementId, ElementId>()

        for root in roots do
            let parent = idOf root.Id

            for child in arrayOrEmpty root.Children do
                ct.ThrowIfCancellationRequested()
                let id = idOf child

                match parents.TryGetValue id with
                | true, existing when existing <> parent ->
                    invalid elementEndpoint "The provider returned multiple parents for an element."
                | true, _ -> ()
                | false, _ -> parents.Add(id, parent)

        parents

    let toChildren (parents: Dictionary<ElementId, ElementId>) (rows: MetagraphElementDto array) =
        if rows.Length <> parents.Count then
            invalid structuredEndpoint "A child referenced by a parent is missing from the snapshot."

        rows
        |> Array.map (fun dto -> element structuredEndpoint (Some parents[idOf dto.Id]) dto)

    let matches kind (row: Element) = Option.forall ((=) row.Type) kind

    interface IGraphRepository with
        member _.GetElementsByType(ElementType kind, limit, ct) =
            run ct (fun () ->
                task {
                    let maximum = pageLimit limit

                    let! response =
                        query
                            { StructuredQueryRequest.Empty with
                                ElementType = kind
                                Take = Nullable maximum
                                Revision = nullableRevision revision
                            }
                            ct

                    enforce maximum response.TotalCount

                    return
                        completeElements response
                        |> Array.map (fun dto ->
                            if dto.Type <> kind then
                                invalid structuredEndpoint "The provider returned an element of an unrequested type."

                            element structuredEndpoint None dto)
                })

        member _.GetElementsByIds(ids, ct) =
            run ct (fun () ->
                task {
                    let ids = unique ct ids

                    if ids.Length = 0 then
                        return [||]
                    else
                        let! atRevision = snapshot ct
                        let! rows = readIds ids atRevision ct
                        return Array.map (element structuredEndpoint None) rows
                })

        member _.GetRelations(ids, kind, direction, limit, ct) =
            run ct (fun () ->
                task {
                    let maximum = pageLimit limit
                    let ids = unique ct ids

                    if ids.Length = 0 then
                        return [||]
                    else
                        let! atRevision = snapshot ct
                        let! roots = readRoots ids atRevision false true ct
                        let selected = ids |> Seq.map idOf |> Set.ofSeq
                        let seen = HashSet<RelationId>()
                        let result = ResizeArray<Relation>()

                        for root in roots do
                            let origin = idOf root.Id

                            for link in arrayOrEmpty root.Links do
                                ct.ThrowIfCancellationRequested()
                                let fromId, toId = idOf link.FromId, idOf link.ToId

                                if fromId <> origin && toId <> origin then
                                    invalid elementEndpoint "A link is unrelated to the element that returned it."

                                let incoming, outgoing = Set.contains toId selected, Set.contains fromId selected

                                let directionMatches =
                                    match direction with
                                    | Incoming -> incoming
                                    | Outgoing -> outgoing
                                    | AnyDirection -> incoming || outgoing

                                if
                                    link.Active
                                    && link.Kind <> "Contains"
                                    && directionMatches
                                    && Option.forall ((=) (RelationType link.Kind)) kind
                                then
                                    let mapped = relation link

                                    if seen.Add mapped.Id then
                                        enforce maximum (result.Count + 1)
                                        result.Add mapped

                        return result.ToArray()
                })

        member _.GetChildren(ids, kind, limit, ct) =
            run ct (fun () ->
                task {
                    let maximum = pageLimit limit
                    let ids = unique ct ids

                    if ids.Length = 0 then
                        return [||]
                    else
                        let! atRevision = snapshot ct
                        let! roots = readRoots ids atRevision true false ct
                        let parents = childReferences ct roots
                        let! rows = readIds (unique ct parents.Keys) atRevision ct
                        let result = toChildren parents rows |> Array.filter (matches kind)
                        enforce maximum result.Length
                        return result
                })

        member _.GetDescendants(root, kind, maxDepth, limit, ct) =
            run ct (fun () ->
                task {
                    let maximum = pageLimit limit
                    let rootId = toGepId root
                    let! atRevision = snapshot ct
                    let visited = HashSet<ElementId>()
                    visited.Add root |> ignore
                    let! start = readRoots [| rootId |] atRevision true false ct
                    let mutable frontier = start
                    let mutable depth = 0
                    let found = ResizeArray<Element>()

                    while frontier.Length > 0 do
                        ct.ThrowIfCancellationRequested()
                        let parents = childReferences ct frontier

                        for id in parents.Keys |> Seq.toArray do
                            if not (visited.Add id) then
                                parents.Remove id |> ignore

                        if parents.Count > 0 && depth >= maxDepth then
                            fail (LimitExceeded("MaxDescendantDepth", maxDepth))

                        let! next = readRoots (unique ct parents.Keys) atRevision true false ct

                        for child in toChildren parents next do
                            if matches kind child then
                                enforce maximum (found.Count + 1)
                                found.Add child

                        depth <- depth + 1
                        frontier <- next

                    return found.ToArray()
                })
