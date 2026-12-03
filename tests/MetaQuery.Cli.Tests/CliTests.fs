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
    let run fileName =
        let root = Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "../.."))
        let cli = Path.Combine(AppContext.BaseDirectory, "MetaQuery.Cli.dll")
        let query = Path.Combine(root, "examples/queries", fileName)
        let fixture = Path.Combine(root, "examples/graph.fixture.json")
        let startInfo = ProcessStartInfo("dotnet")
        startInfo.ArgumentList.Add(cli)
        startInfo.ArgumentList.Add("run")
        startInfo.ArgumentList.Add("--file")
        startInfo.ArgumentList.Add(query)
        startInfo.ArgumentList.Add("--fixture")
        startInfo.ArgumentList.Add(fixture)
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

module CliTests =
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
    let private pendingSource =
        { new IGraphRepository with
            member _.GetElementsByType(_, _, _) =
                TaskCompletionSource<Result<IReadOnlyList<Element>, StorageError>>().Task

            member _.GetElementsByIds(_, _) = failwith "Unexpected ID lookup."
            member _.GetRelations(_, _, _, _, _) = failwith "Unexpected relation lookup."
            member _.GetChildren(_, _, _, _) = failwith "Unexpected children lookup."
            member _.GetDescendants(_, _, _, _, _) = failwith "Unexpected descendants lookup." }

    let private execute query limits cancellationToken =
        task {
            let engine = QueryService(pendingSource, limits) :> IMetaQueryEngine
            let request = { Query = query; Parameters = Dictionary<string, JsonElement>() }
            let! response = engine.Execute(request, cancellationToken).WaitAsync(TimeSpan.FromSeconds(5.0))
            Assert.False(response.Ok)
            return (Assert.Single response.Diagnostics).Code
        }

    let private query = "for $s in elements(\"Student\") return { id: $s.Id }"

    [<Fact>]
    let StalledSource_ReturnsMQ405 () =
        task {
            let limits = { Limits.defaults with ExecutionTimeoutSeconds = 1 }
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
            let! code = execute Unchecked.defaultof<string> Limits.defaults CancellationToken.None
            Assert.Equal("MQ201", code)
        }
