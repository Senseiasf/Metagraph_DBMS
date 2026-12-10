namespace MetaQuery.Application

open System
open System.Threading
open System.Threading.Tasks
open MetaQuery.Core

/// Correlation identifiers that tie a response to its log records, metrics and trace.
[<RequireQualifiedAccess>]
module CorrelationId =
    /// Longest identifier accepted from a caller.
    let maxLength = 128

    let newId () = Guid.NewGuid().ToString("N")

    /// Keeps the caller's identifier when it is non-empty, at most 128 characters long and free
    /// of control characters; issues a new identifier otherwise.
    let normalize (candidate: string | null) =
        let value =
            match candidate with
            | null -> ""
            | text -> text.Trim()

        if
            not (String.IsNullOrEmpty(value))
            && value.Length <= maxLength
            && not (value |> Seq.exists Char.IsControl)
        then
            value
        else
            newId ()

/// Engine entry that carries the caller's correlation identifier into the response.
/// REST hosts use it to honour the `X-Request-Id` header from request to log.
type ICorrelatedMetaQueryEngine =
    abstract Execute:
        request: QueryRequestDto * correlationId: string * cancellationToken: CancellationToken ->
            Task<QueryResponseDto>
