namespace MetaQuery.Core

/// A 1-based position in the query text, with columns measured in UTF-16 code units.
type SourcePosition = { Line: int; Column: int }

/// A half-open range [Start, End) with a length measured in UTF-16 code units.
type SourceSpan =
    {
        Start: SourcePosition
        End: SourcePosition
        Length: int
    }

[<RequireQualifiedAccess>]
type DiagnosticSeverity =
    | Error
    | Warning

type DiagnosticCode = DiagnosticCode of string

type Diagnostic =
    {
        Code: DiagnosticCode
        Severity: DiagnosticSeverity
        Message: string
        Span: SourceSpan option
    }

[<RequireQualifiedAccess>]
type DiagnosticCategory =
    | Lexical
    | Syntax
    | Semantic
    | Execution
    | Storage
    | Internal

[<RequireQualifiedAccess>]
module DiagnosticCodes =
    let MQ100 = DiagnosticCode "MQ100"
    let MQ101 = DiagnosticCode "MQ101"
    let MQ102 = DiagnosticCode "MQ102"
    let MQ103 = DiagnosticCode "MQ103"

    let MQ200 = DiagnosticCode "MQ200"
    let MQ201 = DiagnosticCode "MQ201"
    let MQ202 = DiagnosticCode "MQ202"
    let MQ203 = DiagnosticCode "MQ203"

    let MQ300 = DiagnosticCode "MQ300"
    let MQ301 = DiagnosticCode "MQ301"
    let MQ302 = DiagnosticCode "MQ302"
    let MQ303 = DiagnosticCode "MQ303"
    let MQ304 = DiagnosticCode "MQ304"
    let MQ305 = DiagnosticCode "MQ305"
    let MQ306 = DiagnosticCode "MQ306"
    let MQ307 = DiagnosticCode "MQ307"
    let MQ308 = DiagnosticCode "MQ308"
    let MQ309 = DiagnosticCode "MQ309"

    let MQ400 = DiagnosticCode "MQ400"
    let MQ401 = DiagnosticCode "MQ401"
    let MQ402 = DiagnosticCode "MQ402"
    let MQ403 = DiagnosticCode "MQ403"
    let MQ404 = DiagnosticCode "MQ404"
    let MQ405 = DiagnosticCode "MQ405"
    let MQ406 = DiagnosticCode "MQ406"

    let MQ500 = DiagnosticCode "MQ500"
    let MQ501 = DiagnosticCode "MQ501"
    let MQ502 = DiagnosticCode "MQ502"
    let MQ503 = DiagnosticCode "MQ503"

    let MQ900 = DiagnosticCode "MQ900"

    let private categories =
        [
            DiagnosticCategory.Lexical, [ MQ100; MQ101; MQ102; MQ103 ]
            DiagnosticCategory.Syntax, [ MQ200; MQ201; MQ202; MQ203 ]
            DiagnosticCategory.Semantic, [ MQ300; MQ301; MQ302; MQ303; MQ304; MQ305; MQ306; MQ307; MQ308; MQ309 ]
            DiagnosticCategory.Execution, [ MQ400; MQ401; MQ402; MQ403; MQ404; MQ405; MQ406 ]
            DiagnosticCategory.Storage, [ MQ500; MQ501; MQ502; MQ503 ]
            DiagnosticCategory.Internal, [ MQ900 ]
        ]
        |> List.collect (fun (category, codes) -> codes |> List.map (fun code -> code, category))
        |> Map.ofList

    let all = categories |> Map.keys |> Seq.toList

    let tryClassify code = Map.tryFind code categories
