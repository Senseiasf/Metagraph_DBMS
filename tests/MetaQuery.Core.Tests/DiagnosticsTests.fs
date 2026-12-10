namespace MetaQuery.Core.Tests

open MetaQuery.Core
open Xunit

module DiagnosticsTests =
    [<Fact>]
    let AllCodes_AreDefinedAndClassified () =
        let expected =
            [
                DiagnosticCategory.Lexical, [ 100..103 ]
                DiagnosticCategory.Syntax, [ 200..203 ]
                DiagnosticCategory.Semantic, [ 300..309 ]
                DiagnosticCategory.Execution, [ 400..406 ]
                DiagnosticCategory.Storage, [ 500..503 ]
                DiagnosticCategory.Internal, [ 900 ]
            ]
            |> List.collect (fun (category, numbers) ->
                numbers |> List.map (fun number -> DiagnosticCode $"MQ{number}", Some category))

        let actual =
            DiagnosticCodes.all
            |> List.map (fun code -> code, DiagnosticCodes.tryClassify code)

        Assert.Equal<(DiagnosticCode * DiagnosticCategory option) list>(expected, actual)

    [<Theory>]
    [<InlineData("MQ104")>]
    [<InlineData("MQ999")>]
    [<InlineData("mq100")>]
    [<InlineData("")>]
    let UnknownCodes_HaveNoCategory (text: string) =
        Assert.Equal<DiagnosticCategory option>(None, DiagnosticCodes.tryClassify (DiagnosticCode text))
