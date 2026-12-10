namespace MetaQuery.Core

open System
open System.Collections.Generic
open System.Threading
open System.Threading.Tasks

type PageLimit = PageLimit of int

type StorageError =
    | ProviderUnavailable of endpoint: string * inner: exn
    | ProviderTimeout of endpoint: string
    | ProviderRejected of statusCode: int * details: string
    | InvalidProviderResponse of endpoint: string * details: string
    | LimitExceeded of name: string * value: int

type StorageResult<'T> = Task<Result<IReadOnlyList<'T>, StorageError>>

type IGraphRepository =
    abstract GetElementsByType: ElementType * PageLimit * CancellationToken -> StorageResult<Element>
    abstract GetElementsByIds: IReadOnlyList<ElementId> * CancellationToken -> StorageResult<Element>

    abstract GetRelations:
        IReadOnlyList<ElementId> * RelationType option * Direction * PageLimit * CancellationToken ->
            StorageResult<Relation>

    abstract GetChildren:
        IReadOnlyList<ElementId> * ElementType option * PageLimit * CancellationToken -> StorageResult<Element>

    abstract GetDescendants:
        ElementId * ElementType option * maxDepth: int * PageLimit * CancellationToken -> StorageResult<Element>
