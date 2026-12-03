namespace MetaQuery.Core

open System
open System.Collections.Generic
open System.Text.Json
open System.Threading
open System.Threading.Tasks

type PositionDto = { Line: int; Column: int }

type DiagnosticDto =
    {
        Code: string
        Severity: string
        Message: string
        Start: PositionDto | null
        End: PositionDto | null
    }

type TimingsDto =
    {
        TotalMs: decimal
        LexParseMs: decimal
        SemanticPlanMs: decimal
        ExecutionMs: decimal
    }

type QueryRequestDto =
    {
        Query: string
        Parameters: Dictionary<string, JsonElement> | null
    }

type QueryResponseDto =
    {
        Ok: bool
        CorrelationId: string
        Columns: string array
        Rows: JsonElement array array
        Diagnostics: DiagnosticDto array
        TimingsMs: TimingsDto
    }

type IMetaQueryEngine =
    abstract Execute: QueryRequestDto * CancellationToken -> Task<QueryResponseDto>
