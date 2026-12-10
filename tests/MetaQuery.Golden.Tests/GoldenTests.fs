namespace MetaQuery_Golden_Tests

open System.Collections.Generic
open System.IO
open System.Text.Json
open System.Threading
open MetaQuery.Application
open MetaQuery.Core
open MetaQuery.Storage.InMemory
open Xunit

module private Examples =
    let root = Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "../../examples"))
    let queries = Path.Combine(root, "queries")

    let loadParameters (queryPath: string) =
        let directory =
            Path.GetDirectoryName(queryPath) |> Option.ofObj |> Option.defaultValue ""

        let name = Path.GetFileNameWithoutExtension(queryPath)
        let paramsPath = Path.Combine(directory, $"{name}.params.json")

        if File.Exists(paramsPath) then
            let document = JsonElement.Parse(File.ReadAllText(paramsPath))

            Assert.Equal(JsonValueKind.Object, document.ValueKind)

            let parameters = Dictionary<string, JsonElement>()

            for property in document.EnumerateObject() do
                parameters[property.Name] <- property.Value.Clone()

            parameters
        else
            Dictionary<string, JsonElement>()

    let engine =
        lazy
            match FixtureLoader.load (Path.Combine(root, "graph.fixture.json")) with
            | Ok fixture -> QueryService(InMemoryGraphRepository(fixture)) :> IMetaQueryEngine
            | Error message -> failwith $"Could not load the golden-test fixture: {message}"

type GoldenTests() =
    static member PublishedQueries =
        let cases = TheoryData<string>()

        for path in
            Directory.GetFiles(Examples.queries, "*.mq", SearchOption.TopDirectoryOnly)
            |> Array.sort do
            cases.Add(Path.GetFileName(path))

        cases

    [<Theory>]
    [<MemberData(nameof GoldenTests.PublishedQueries)>]
    member _.PublishedQueryMatchesExpected(fileName: string) =
        task {
            let expectedName = $"{Path.GetFileNameWithoutExtension(fileName)}.json"
            let expectedPath = Path.Combine(Examples.root, "expected", expectedName)
            Assert.True(File.Exists(expectedPath), $"Missing expected result for {fileName}: {expectedPath}")
            let expected = JsonElement.Parse(File.ReadAllText(expectedPath))

            let queryPath = Path.Combine(Examples.queries, fileName)

            let request =
                {
                    Query = File.ReadAllText(queryPath)
                    Parameters = Examples.loadParameters queryPath
                }

            let! actual = Examples.engine.Value.Execute(request, CancellationToken.None)

            Assert.Equal(expected.GetProperty("ok").GetBoolean(), actual.Ok)
            let expectedColumns = expected.GetProperty("columns")

            Assert.True(
                JsonElement.DeepEquals(expectedColumns, JsonSerializer.SerializeToElement(actual.Columns)),
                $"{fileName}: expected columns {expectedColumns.GetRawText()}"
            )

            let expectedRows = expected.GetProperty("rows")
            Assert.Equal(expectedRows.GetArrayLength(), actual.Rows.Length)

            for index in 0 .. actual.Rows.Length - 1 do
                let expectedRow = expectedRows[index]
                let actualRow = JsonSerializer.SerializeToElement(actual.Rows[index])

                Assert.True(
                    JsonElement.DeepEquals(expectedRow, actualRow),
                    $"{fileName}, row {index + 1}: expected {expectedRow.GetRawText()}, got {actualRow.GetRawText()}"
                )

            let expectedDiagnostics = expected.GetProperty("diagnostics")
            Assert.Equal(expectedDiagnostics.GetArrayLength(), actual.Diagnostics.Length)

            for index in 0 .. actual.Diagnostics.Length - 1 do
                let diagnostic = actual.Diagnostics[index]
                let expectedDiagnostic = expectedDiagnostics[index]
                let start = expectedDiagnostic.GetProperty("start")
                let finish = expectedDiagnostic.GetProperty("end")
                Assert.Equal(expectedDiagnostic.GetProperty("code").GetString(), diagnostic.Code)

                let assertPosition (expectedPosition: JsonElement) (actualPosition: PositionDto | null) =
                    match actualPosition with
                    | null -> Assert.Equal(JsonValueKind.Null, expectedPosition.ValueKind)
                    | position ->
                        Assert.Equal(JsonValueKind.Object, expectedPosition.ValueKind)
                        Assert.Equal(expectedPosition.GetProperty("line").GetInt32(), position.Line)
                        Assert.Equal(expectedPosition.GetProperty("column").GetInt32(), position.Column)

                assertPosition start diagnostic.Start
                assertPosition finish diagnostic.End
        }

    [<Fact>]
    member _.LoadParameters_ReadsOptionalParamsJsonFile() =
        let withParams =
            Examples.loadParameters (Path.Combine(Examples.queries, "drafts", "external-course.mq"))

        Assert.Equal(1, withParams.Count)
        Assert.Equal(2L, withParams["course"].GetInt64())

        let withoutParams =
            Examples.loadParameters (Path.Combine(Examples.queries, "students-course.mq"))

        Assert.Empty(withoutParams)
