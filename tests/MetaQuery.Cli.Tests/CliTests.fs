namespace MetaQuery_Cli_Tests

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open MetaQuery.Application
open MetaQuery.Core
open Xunit

module private Cli =
    let invoke arguments =
        let root = Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "../.."))
        let cli = Path.Combine(AppContext.BaseDirectory, "MetaQuery.Cli.dll")
        let startInfo = ProcessStartInfo("dotnet")
        startInfo.ArgumentList.Add(cli)
        startInfo.ArgumentList.Add("run")

        for argument in arguments do
            startInfo.ArgumentList.Add(argument)

        startInfo.WorkingDirectory <- root
        startInfo.RedirectStandardOutput <- true
        startInfo.RedirectStandardError <- true
        startInfo.UseShellExecute <- false

        use childProcess = new Process()
        childProcess.StartInfo <- startInfo
        childProcess.Start() |> ignore
        let outputTask = childProcess.StandardOutput.ReadToEndAsync()
        let errorTask = childProcess.StandardError.ReadToEndAsync()

        if not (childProcess.WaitForExit(15000)) then
            childProcess.Kill(entireProcessTree = true)
            failwith "MetaQuery CLI did not exit within 15 seconds."

        childProcess.ExitCode, outputTask.Result, errorTask.Result

    let run fileName =
        invoke
            [
                "--file"
                "examples/queries/" + fileName
                "--fixture"
                "examples/graph.fixture.json"
            ]

module CliTests =
    [<Fact>]
    let EmptyFixturePath_ExitsWithUsageError () =
        let exitCode, output, error =
            Cli.invoke [ "--file"; "examples/queries/students-course.mq"; "--fixture"; "" ]

        Assert.Equal(1, exitCode)
        Assert.Equal("", output)
        Assert.Contains("--fixture requires a non-empty path.", error)

    [<Fact>]
    let InvalidParameterFormat_ExitsWithUsageError () =
        let exitCode, output, error =
            Cli.invoke
                [
                    "--file"
                    "examples/queries/students-course.mq"
                    "--fixture"
                    "examples/graph.fixture.json"
                    "--param"
                    "invalid"
                ]

        Assert.Equal(1, exitCode)
        Assert.Equal("", output)
        Assert.Contains("Parameter must have the form name=value.", error)

    [<Fact>]
    let NonScalarParameter_ViaCliParam_ReturnsMQ400WithoutSpan () =
        let exitCode, output, error =
            Cli.invoke
                [
                    "--file"
                    "examples/queries/students-course.mq"
                    "--fixture"
                    "examples/graph.fixture.json"
                    "--param"
                    "course=[1,2]"
                ]

        Assert.Equal(1, exitCode)
        Assert.True(String.IsNullOrWhiteSpace(error), error)

        let root = JsonElement.Parse(output)
        Assert.False(root.GetProperty("ok").GetBoolean())

        let diagnostic = root.GetProperty("diagnostics").EnumerateArray() |> Seq.exactlyOne

        Assert.Equal("MQ400", diagnostic.GetProperty("code").GetString())
        Assert.Equal(JsonValueKind.Null, diagnostic.GetProperty("start").ValueKind)
        Assert.Equal(JsonValueKind.Null, diagnostic.GetProperty("end").ValueKind)

    let private externalCourseQuery =
        "declare variable $course external;\nfor $s in elements(\"Student\")\nwhere $s.Course = $course\nreturn { id: $s.Id, name: $s.Name }"

    [<Fact>]
    let ExternalCourse_WithCliParam_ReturnsTwoRows () =
        let exitCode, output, error =
            Cli.invoke
                [
                    "--query"
                    externalCourseQuery
                    "--fixture"
                    "examples/graph.fixture.json"
                    "--param"
                    "course=2"
                ]

        Assert.Equal(0, exitCode)
        Assert.True(String.IsNullOrWhiteSpace(error), error)

        let root = JsonElement.Parse(output)
        Assert.True(root.GetProperty("ok").GetBoolean())
        let rows = root.GetProperty("rows")
        Assert.Equal(2, rows.GetArrayLength())
        let firstRow = rows[0]
        let secondRow = rows[1]
        Assert.Equal("s-1", firstRow[0].GetString())
        Assert.Equal("s-4", secondRow[0].GetString())

    [<Fact>]
    let ExternalCourse_MissingCliParam_ReturnsMQ307WithDeclarationSpan () =
        let exitCode, output, error =
            Cli.invoke [ "--query"; externalCourseQuery; "--fixture"; "examples/graph.fixture.json" ]

        Assert.Equal(1, exitCode)
        Assert.True(String.IsNullOrWhiteSpace(error), error)

        let root = JsonElement.Parse(output)
        Assert.False(root.GetProperty("ok").GetBoolean())
        let diagnostic = root.GetProperty("diagnostics").EnumerateArray() |> Seq.exactlyOne
        Assert.Equal("MQ307", diagnostic.GetProperty("code").GetString())
        Assert.Equal(1, diagnostic.GetProperty("start").GetProperty("line").GetInt32())
        Assert.Equal(1, diagnostic.GetProperty("start").GetProperty("column").GetInt32())
        Assert.Equal(1, diagnostic.GetProperty("end").GetProperty("line").GetInt32())
        Assert.Equal(35, diagnostic.GetProperty("end").GetProperty("column").GetInt32())

    [<Fact>]
    let ExternalCourse_WithExtraCliParam_ReturnsMQ307WithoutSpan () =
        let exitCode, output, error =
            Cli.invoke
                [
                    "--file"
                    "examples/queries/students-course.mq"
                    "--fixture"
                    "examples/graph.fixture.json"
                    "--param"
                    "extra=1"
                ]

        Assert.Equal(1, exitCode)
        Assert.True(String.IsNullOrWhiteSpace(error), error)

        let root = JsonElement.Parse(output)
        Assert.False(root.GetProperty("ok").GetBoolean())
        let diagnostic = root.GetProperty("diagnostics").EnumerateArray() |> Seq.exactlyOne
        Assert.Equal("MQ307", diagnostic.GetProperty("code").GetString())
        Assert.Equal(JsonValueKind.Null, diagnostic.GetProperty("start").ValueKind)
        Assert.Equal(JsonValueKind.Null, diagnostic.GetProperty("end").ValueKind)

    [<Fact>]
    let ExternalCourse_WithNullCliParam_ReturnsZeroRows () =
        let exitCode, output, error =
            Cli.invoke
                [
                    "--query"
                    externalCourseQuery
                    "--fixture"
                    "examples/graph.fixture.json"
                    "--param"
                    "course=null"
                ]

        Assert.Equal(0, exitCode)
        Assert.True(String.IsNullOrWhiteSpace(error), error)

        let root = JsonElement.Parse(output)
        Assert.True(root.GetProperty("ok").GetBoolean())
        Assert.Equal(0, root.GetProperty("rows").GetArrayLength())

    [<Fact>]
    let NonBooleanFilter_ReturnsSpanOfPredicate () =
        let query = "for $s in elements('Student')\nwhere $s.Course\nreturn { id: $s.Id }"

        let exitCode, output, _ =
            Cli.invoke [ "--query"; query; "--fixture"; "examples/graph.fixture.json" ]

        Assert.Equal(1, exitCode)

        let diagnostic =
            (JsonElement.Parse(output).GetProperty("diagnostics").EnumerateArray())
            |> Seq.exactlyOne

        Assert.Equal("MQ400", diagnostic.GetProperty("code").GetString())
        let start = diagnostic.GetProperty("start")
        let finish = diagnostic.GetProperty("end")
        Assert.Equal(2, start.GetProperty("line").GetInt32())
        Assert.Equal(7, start.GetProperty("column").GetInt32())
        Assert.Equal(2, finish.GetProperty("line").GetInt32())
        Assert.Equal(16, finish.GetProperty("column").GetInt32())

    [<Fact>]
    let StudentsCourse_ReturnsTwoRows () =
        let exitCode, output, error = Cli.run "students-course.mq"
        Assert.Equal(0, exitCode)
        Assert.True(String.IsNullOrWhiteSpace(error), error)

        let root = JsonElement.Parse(output)
        Assert.True(root.GetProperty("ok").GetBoolean())
        Assert.Equal(2, root.GetProperty("rows").GetArrayLength())

    [<Fact>]
    let UnknownVariable_ReturnsMQ300AndFailureExitCode () =
        let exitCode, output, error = Cli.run "unknown-variable.mq"
        Assert.Equal(1, exitCode)
        Assert.True(String.IsNullOrWhiteSpace(error), error)

        let root = JsonElement.Parse(output)
        Assert.False(root.GetProperty("ok").GetBoolean())
        let firstDiagnostic = root.GetProperty("diagnostics").EnumerateArray() |> Seq.head
        let code = firstDiagnostic.GetProperty("code").GetString()
        Assert.Equal("MQ300", code)
        let start = firstDiagnostic.GetProperty("start")
        let finish = firstDiagnostic.GetProperty("end")
        Assert.Equal(2, start.GetProperty("line").GetInt32())
        Assert.Equal(7, start.GetProperty("column").GetInt32())
        Assert.Equal(2, finish.GetProperty("line").GetInt32())
        Assert.Equal(9, finish.GetProperty("column").GetInt32())

module QueryServiceTests =
    [<Fact>]
    let OmittedParameters_UseEmptyDictionary () =
        task {
            let options =
                JsonSerializerOptions(PropertyNamingPolicy = JsonNamingPolicy.CamelCase)

            let request =
                JsonSerializer.Deserialize<QueryRequestDto>(
                    """{"query":"for $s in elements('Student') return { id: $s.Id }"}""",
                    options
                )

            let snapshot = { Elements = Map.empty; Relations = [] }

            let engine =
                QueryService(MetaQuery.Storage.InMemory.InMemoryGraphRepository(snapshot)) :> IMetaQueryEngine

            match request with
            | null -> Assert.Fail("Expected a query request.")
            | dto ->
                let! result = engine.Execute(dto, CancellationToken.None)
                Assert.True(result.Ok)
                Assert.Empty(result.Diagnostics)
        }

    let private pendingSource =
        { new IGraphRepository with
            member _.GetElementsByType(_, _, _) =
                TaskCompletionSource<Result<IReadOnlyList<Element>, StorageError>>().Task

            member _.GetElementsByIds(_, _) = failwith "Unexpected ID lookup."
            member _.GetRelations(_, _, _, _, _) = failwith "Unexpected relation lookup."
            member _.GetChildren(_, _, _, _) = failwith "Unexpected children lookup."

            member _.GetDescendants(_, _, _, _, _) =
                failwith "Unexpected descendants lookup."
        }

    let private execute query limits cancellationToken =
        task {
            let engine = QueryService(pendingSource, limits) :> IMetaQueryEngine

            let request =
                {
                    Query = query
                    Parameters = Dictionary<string, JsonElement>()
                }

            let! response =
                engine.Execute(request, cancellationToken).WaitAsync(TimeSpan.FromSeconds(5.0))

            Assert.False(response.Ok)
            let diagnostic = Assert.Single response.Diagnostics
            Assert.Null(diagnostic.Start)
            Assert.Null(diagnostic.End)
            return diagnostic.Code
        }

    let private query = "for $s in elements(\"Student\") return { id: $s.Id }"

    [<Fact>]
    let StalledSource_ReturnsMQ405 () =
        task {
            let limits =
                { Limits.defaults with
                    ExecutionTimeoutSeconds = 1
                }

            let! code = execute query limits CancellationToken.None
            Assert.Equal("MQ405", code)
        }

    [<Fact>]
    let CallerCancellation_ReturnsMQ406 () =
        task {
            use cancellation = new CancellationTokenSource()
            cancellation.Cancel()
            let! code = execute query Limits.defaults cancellation.Token
            Assert.Equal("MQ406", code)
        }

    [<Fact>]
    let NullQuery_ReturnsMQ201 () =
        task {
            let! code =
                execute Unchecked.defaultof<string> Limits.defaults CancellationToken.None

            Assert.Equal("MQ201", code)
        }

    [<Fact>]
    let MaxRowsExceeded_ReturnsMQ403 () =
        task {
            let root = Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "../.."))
            let fixturePath = Path.Combine(root, "examples", "graph.fixture.json")

            match MetaQuery.Storage.InMemory.FixtureLoader.load fixturePath with
            | Error message -> Assert.Fail(message)
            | Ok fixture ->
                let limits = { Limits.defaults with MaxRows = 1 }

                let engine =
                    QueryService(MetaQuery.Storage.InMemory.InMemoryGraphRepository(fixture), limits)
                    :> IMetaQueryEngine

                let request =
                    {
                        Query = query
                        Parameters = Dictionary<string, JsonElement>()
                    }

                let! response = engine.Execute(request, CancellationToken.None)
                Assert.False(response.Ok)
                let diagnostic = Assert.Single response.Diagnostics
                Assert.Equal("MQ403", diagnostic.Code)
                Assert.Null(diagnostic.Start)
                Assert.Null(diagnostic.End)
        }
