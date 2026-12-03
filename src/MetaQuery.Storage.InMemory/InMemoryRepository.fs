namespace MetaQuery.Storage.InMemory

open System.Collections.Generic
open System.Threading
open System.Threading.Tasks
open MetaQuery.Core

type InMemoryGraphRepository(snapshot: GraphSnapshot, elementOrder: ElementId list) =
    let elements = elementOrder |> List.map (fun id -> snapshot.Elements[id])

    let children = elements |> List.groupBy _.ParentId |> Map.ofList

    let directChildren parent =
        Map.tryFind (Some parent) children |> Option.defaultValue []

    let matches requested (element: Element) =
        requested |> Option.forall ((=) element.Type)

    let cancellable (ct: CancellationToken) items =
        seq {
            for item in items do
                ct.ThrowIfCancellationRequested()
                yield item
        }

    let withIds (ct: CancellationToken) ids (run: Set<ElementId> -> StorageResult<'T>) =
        task {
            ct.ThrowIfCancellationRequested()
            let requested = ids |> cancellable ct |> Set.ofSeq
            return! run requested
        }

    let read (ct: CancellationToken) (items: seq<'T>) : StorageResult<'T> =
        task {
            ct.ThrowIfCancellationRequested()
            let result = ResizeArray<'T>()

            for item in items do
                ct.ThrowIfCancellationRequested()
                result.Add item

            ct.ThrowIfCancellationRequested()
            return Ok(result :> IReadOnlyList<'T>)
        }

    let page (PageLimit limit) ct items =
        task {
            if limit <= 0 then
                return Error(LimitExceeded("PageLimit", limit))
            else
                let! result =
                    read ct (Seq.truncate (if limit = System.Int32.MaxValue then limit else limit + 1) items)

                return
                    result
                    |> Result.bind (fun rows ->
                        if rows.Count > limit then
                            Error(LimitExceeded("PageLimit", limit))
                        else
                            Ok rows)
        }

    new(fixture: Fixture) = InMemoryGraphRepository(fixture.Snapshot, fixture.ElementOrder)

    new(snapshot: GraphSnapshot) = InMemoryGraphRepository(snapshot, snapshot.Elements |> Map.keys |> Seq.toList)

    interface IGraphRepository with
        member _.GetElementsByType(elementType, limit, ct) =
            elements
            |> cancellable ct
            |> Seq.filter (matches (Some elementType))
            |> page limit ct

        member _.GetElementsByIds(ids, ct) =
            withIds ct ids (fun requested ->
                elements
                |> cancellable ct
                |> Seq.filter (fun e -> Set.contains e.Id requested)
                |> read ct)

        member _.GetRelations(ids, relationType, direction, limit, ct) =
            withIds ct ids (fun requested ->
                snapshot.Relations
                |> cancellable ct
                |> Seq.filter (fun relation ->
                    let endpointMatches =
                        match direction with
                        | Outgoing -> Set.contains relation.From requested
                        | Incoming -> Set.contains relation.To requested
                        | AnyDirection -> Set.contains relation.From requested || Set.contains relation.To requested

                    endpointMatches && Option.forall ((=) relation.Type) relationType)
                |> page limit ct)

        member _.GetChildren(ids, elementType, limit, ct) =
            withIds ct ids (fun requested ->
                elements
                |> cancellable ct
                |> Seq.filter (fun e ->
                    matches elementType e
                    && Option.exists (fun id -> Set.contains id requested) e.ParentId)
                |> page limit ct)

        member _.GetDescendants(root, elementType, maxDepth, limit, ct) =
            task {
                ct.ThrowIfCancellationRequested()
                let visited = HashSet<ElementId>()
                let pending = Queue<ElementId * int>()
                let found = ResizeArray<Element>()
                let (PageLimit count) = limit
                let mutable error = None
                visited.Add root |> ignore
                pending.Enqueue(root, 0)

                while pending.Count > 0 && Option.isNone error do
                    ct.ThrowIfCancellationRequested()
                    let parent, depth = pending.Dequeue()

                    for child in directChildren parent |> cancellable ct do
                        if Option.isNone error && visited.Add child.Id then
                            if depth >= maxDepth then
                                error <- Some(LimitExceeded("MaxDescendantDepth", maxDepth))
                            else
                                pending.Enqueue(child.Id, depth + 1)

                                if matches elementType child then
                                    if found.Count >= count then
                                        error <- Some(LimitExceeded("PageLimit", count))
                                    else
                                        found.Add child

                match error with
                | Some failure -> return Error failure
                | None -> return! page limit ct found
            }
