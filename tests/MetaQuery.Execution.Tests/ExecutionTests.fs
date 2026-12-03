namespace MetaQuery_Execution_Tests

open System
open System.IO
open System.Threading
open MetaQuery.Core
open MetaQuery.Execution
open MetaQuery.Storage.InMemory
open Xunit

module private TestData =
    let span =
        {
            Start = { Line = 1; Column = 1 }
            End = { Line = 1; Column = 1 }
            Length = 0
        }

    let repository () =
        let path = Path.Combine(__SOURCE_DIRECTORY__, "../../examples/graph.fixture.json")

        match FixtureLoader.load path with
        | Ok fixture -> InMemoryGraphRepository(fixture) :> IGraphRepository
        | Error message -> failwith message

    let source = PlanOperator.Source(VariableName "s", ElementType "Student")

    let projection =
        ObjectProjection
            [
                PropertyName "id", Property(Variable(VariableName "s", span), PropertyName "Id", span)
                PropertyName "name", Property(Variable(VariableName "s", span), PropertyName "Name", span)
            ]

    let courseFilter =
        Binary(
            BinaryOperator.Equal,
            Property(Variable(VariableName "s", span), PropertyName "Course", span),
            Literal(IntegerValue 2L, span),
            span
        )

module ExecutionTests =
    [<Fact>]
    let SourceAndProject_ReturnAllStudents () =
        let plan = [ TestData.source; PlanOperator.Project TestData.projection ]

        let result =
            PlanExecutor.execute (TestData.repository ()) Limits.defaults Map.empty plan CancellationToken.None
            |> fun task -> task.Result

        match result with
        | Ok queryResult ->
            Assert.Equal(6, queryResult.Rows.Length)
            Assert.Equal<ColumnName list>([ ColumnName "id"; ColumnName "name" ], queryResult.Columns)
        | Error error -> Assert.Fail(sprintf "Unexpected execution error: %A" error)

    [<Fact>]
    let Filter_UsesValueOpsForEquality () =
        let plan =
            [
                TestData.source
                PlanOperator.Filter TestData.courseFilter
                PlanOperator.Project TestData.projection
            ]

        let result =
            PlanExecutor.execute (TestData.repository ()) Limits.defaults Map.empty plan CancellationToken.None
            |> fun task -> task.Result

        match result with
        | Ok queryResult ->
            Assert.Equal(2, queryResult.Rows.Length)
            Assert.Equal(Scalar(StringValue "s-1"), queryResult.Rows[0][0])
            Assert.Equal(Scalar(StringValue "s-4"), queryResult.Rows[1][0])
        | Error error -> Assert.Fail(sprintf "Unexpected execution error: %A" error)

    [<Fact>]
    let MissingProperty_ProjectsNullValue () =
        let projection =
            ObjectProjection
                [
                    PropertyName "rating",
                    Property(Variable(VariableName "s", TestData.span), PropertyName "Rating", TestData.span)
                ]

        let plan = [ TestData.source; PlanOperator.Project projection ]

        let result =
            PlanExecutor.execute (TestData.repository ()) Limits.defaults Map.empty plan CancellationToken.None
            |> fun task -> task.Result

        match result with
        | Ok queryResult -> Assert.Equal(Scalar NullValue, queryResult.Rows[4][0])
        | Error error -> Assert.Fail(sprintf "Unexpected execution error: %A" error)

    [<Fact>]
    let MaxRows_ReturnsMQ403 () =
        let limits = { Limits.defaults with MaxRows = 1 }
        let plan = [ TestData.source; PlanOperator.Project TestData.projection ]

        let result =
            PlanExecutor.execute (TestData.repository ()) limits Map.empty plan CancellationToken.None
            |> fun task -> task.Result

        match result with
        | Error(ExecutionError.Diagnostic diagnostic) -> Assert.Equal(DiagnosticCodes.MQ403, diagnostic.Code)
        | other -> Assert.Fail(sprintf "Expected MQ403, got %A" other)

    [<Fact>]
    let NoMatchingElements_ReturnsColumnsAndNoRows () =
        task {
            let source = PlanOperator.Source(VariableName "s", ElementType "MissingType")
            let plan = [ source; PlanOperator.Project TestData.projection ]

            let! result =
                PlanExecutor.execute (TestData.repository ()) Limits.defaults Map.empty plan CancellationToken.None

            match result with
            | Ok queryResult ->
                Assert.Equal<ColumnName list>([ ColumnName "id"; ColumnName "name" ], queryResult.Columns)
                Assert.Empty(queryResult.Rows)
            | Error error -> Assert.Fail(sprintf "Unexpected execution error: %A" error)
        }

    [<Fact>]
    let MaxSourceRows_PropagatesStorageLimit () =
        task {
            let limits =
                { Limits.defaults with
                    MaxSourceRows = 1
                }

            let plan = [ TestData.source; PlanOperator.Project TestData.projection ]

            let! result =
                PlanExecutor.execute (TestData.repository ()) limits Map.empty plan CancellationToken.None

            match result with
            | Error(ExecutionError.Storage(LimitExceeded("PageLimit", 1))) -> ()
            | other -> Assert.Fail(sprintf "Expected storage limit error, got %A" other)
        }

    [<Fact>]
    let Cancellation_ReturnsMQ406 () =
        use cancellation = new CancellationTokenSource()
        cancellation.Cancel()
        let plan = [ TestData.source; PlanOperator.Project TestData.projection ]

        let result =
            PlanExecutor.execute (TestData.repository ()) Limits.defaults Map.empty plan cancellation.Token
            |> fun task -> task.Result

        match result with
        | Error(ExecutionError.Diagnostic diagnostic) -> Assert.Equal(DiagnosticCodes.MQ406, diagnostic.Code)
        | other -> Assert.Fail(sprintf "Expected MQ406, got %A" other)
