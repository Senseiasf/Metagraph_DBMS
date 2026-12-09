module MetaQuery_Execution_Tests.PlanExecutorTests

open System
open System.Collections.Generic
open System.Threading
open System.Threading.Tasks
open MetaQuery.Core
open MetaQuery.Execution
open Xunit

let private span =
    {
        Start = { Line = 1; Column = 1 }
        End = { Line = 1; Column = 2 }
        Length = 1
    }

let private root = VariableName "root"
let private child = VariableName "child"
let private node = ElementType "Node"
let private source = PlanOperator.Source(root, node)

let private property variable name =
    Property(Variable(variable, span), PropertyName name, span)

let private project expression =
    PlanOperator.Project(ValueProjection expression)

let private invoke name arg =
    FunctionCall(FunctionName name, [ arg ], span)

let private element id parent properties : Element =
    {
        Id = ElementId id
        Type = node
        ParentId = parent
        Properties = Map.ofList properties
    }

let private identify id = element id None []

let private rows (values: 'T array) : StorageResult<'T> =
    Task.FromResult(Ok(values :> IReadOnlyList<'T>))

type private Repository(elements: Element array) =
    member val ChildrenCalls = 0 with get, set
    member val DescendantCalls: (ElementId * int) list = [] with get, set
    member val RelationCalls = 0 with get, set
    member val IdCalls = 0 with get, set
    member val Relations: Relation array = [||] with get, set
    member val Descendants: Element array = [||] with get, set
    member val SourceError: StorageError option = None with get, set

    interface IGraphRepository with
        member this.GetElementsByType(_, _, _) =
            match this.SourceError with
            | Some error -> Task.FromResult(Error error)
            | None -> rows elements

        member this.GetElementsByIds(ids, _) =
            this.IdCalls <- this.IdCalls + 1
            [| for ElementId id in ids -> identify id |] |> rows

        member this.GetRelations(_, _, _, _, _) =
            this.RelationCalls <- this.RelationCalls + 1
            rows this.Relations

        member this.GetChildren(ids, _, _, _) =
            this.ChildrenCalls <- this.ChildrenCalls + 1
            [| for id in ids -> element "child" (Some id) [] |] |> rows

        member this.GetDescendants(id, _, depth, _, _) =
            this.DescendantCalls <- (id, depth) :: this.DescendantCalls

            if depth = 1 then
                Task.FromResult(Error(LimitExceeded("MaxDescendantDepth", depth)))
            else
                rows this.Descendants

let private execute repository limits plan =
    PlanExecutor.execute repository limits Map.empty plan CancellationToken.None

let private assertRows expected =
    function
    | Ok result -> Assert.Equal<Row list>(expected, result.Rows)
    | Error error -> Assert.Fail(sprintf "Unexpected execution error: %A" error)

let private assertCode expected =
    function
    | Error(ExecutionError.Diagnostic diagnostic) -> Assert.Equal<DiagnosticCode>(expected, diagnostic.Code)
    | other -> Assert.Fail(sprintf "Expected a diagnostic, got %A" other)

[<Theory>]
[<InlineData(150, 1)>]
[<InlineData(450, 3)>]
let NavigationBatching_GroupsByNavigationBatchSize count expected =
    task {
        let repository = Repository(Array.init count (string >> identify))

        let plan =
            [
                source
                PlanOperator.Expand(child, root, Axis.Children, None)
                project (property child "Id")
            ]

        let! result = execute repository Limits.defaults plan
        assertRows (List.replicate count [ Scalar(StringValue "child") ]) result
        Assert.Equal<int>(expected, repository.ChildrenCalls)
    }

[<Fact>]
let Descendants_ReusesRepeatedRootWithinEachBatch () =
    task {
        let repository =
            Repository(Array.create 3 (identify "root"), Descendants = [| identify "descendant" |])

        let limits =
            { Limits.defaults with
                NavigationBatchSize = 2
                MaxDescendantDepth = 5
            }

        let plan =
            [
                source
                PlanOperator.Expand(child, root, Axis.Descendants, None)
                project (property child "Id")
            ]

        let! result = execute repository limits plan
        assertRows (List.replicate 3 [ Scalar(StringValue "descendant") ]) result
        Assert.Equal<(ElementId * int) list>(List.replicate 2 (ElementId "root", 5), repository.DescendantCalls)

        let! overflow = execute repository { limits with MaxDescendantDepth = 1 } plan
        assertCode DiagnosticCodes.MQ404 overflow
    }

[<Fact>]
let Neighbors_AllThreeDirections () =
    task {
        let relation id origin destination =
            {
                Id = RelationId id
                Type = RelationType "R"
                From = ElementId origin
                To = ElementId destination
                Properties = Map.empty
            }

        let repository =
            Repository(
                [| identify "root" |],
                Relations =
                    [|
                        relation "1" "root" "out"
                        relation "2" "in" "root"
                        relation "3" "root" "out"
                    |]
            )

        for axis, expected in
            [
                Axis.Outgoing, [ "out"; "out" ]
                Axis.Incoming, [ "in" ]
                Axis.AnyDirection, [ "out"; "in"; "out" ]
            ] do
            let! result =
                execute
                    repository
                    Limits.defaults
                    [
                        source
                        PlanOperator.Expand(child, root, axis, Some "R")
                        project (property child "Id")
                    ]

            assertRows (expected |> List.map (fun value -> [ Scalar(StringValue value) ])) result

        Assert.Equal(3, repository.RelationCalls)
        Assert.Equal(3, repository.IdCalls)
    }

[<Fact>]
let Sort_UsesStableMultiKeyOrderingWithNulls () =
    task {
        let item id score group =
            element id None [ PropertyName "score", score; PropertyName "group", StringValue group ]

        let repository =
            Repository
                [|
                    item "a" (IntegerValue 2L) "B"
                    item "b" NullValue "A"
                    item "c" (IntegerValue 2L) "A"
                    item "d" (DecimalValue 2M) "A"
                |]

        let order desc name =
            {
                Expression = property root name
                Descending = desc
                Span = span
            }

        let letVar = VariableName "id"

        let plan =
            [
                source
                PlanOperator.Compute(letVar, property root "Id")
                PlanOperator.Sort [ order true "score"; order false "group" ]
                project (Variable(letVar, span))
            ]

        let! result = execute repository Limits.defaults plan
        assertRows ([ "b"; "c"; "d"; "a" ] |> List.map (StringValue >> Scalar >> List.singleton)) result

        let! paged =
            execute
                repository
                { Limits.defaults with MaxRows = 2 }
                (plan @ [ PlanOperator.Offset 1; PlanOperator.Limit 2 ])

        assertRows [ [ Scalar(StringValue "c") ]; [ Scalar(StringValue "d") ] ] paged
    }

[<Fact>]
let Aggregate_ProjectsOneRowOnEmptyInput () =
    task {
        let projection =
            ObjectProjection
                [
                    PropertyName "count", invoke "count" (Variable(root, span))
                    PropertyName "sum", invoke "sum" (property root "value")
                    PropertyName "min", invoke "min" (property root "value")
                    PropertyName "max", invoke "max" (property root "value")
                ]

        let! result =
            execute (Repository [||]) Limits.defaults [ source; PlanOperator.Aggregate projection ]

        assertRows
            [
                [
                    Scalar(IntegerValue 0L)
                    Scalar(IntegerValue 0L)
                    Scalar NullValue
                    Scalar NullValue
                ]
            ]
            result
    }

[<Fact>]
let Aggregate_EvaluatesArithmeticAcrossAggregates () =
    task {
        let item id value =
            element id None [ PropertyName "value", value ]

        let argument = property root "value"

        let average =
            Binary(BinaryOperator.Divide, invoke "sum" argument, invoke "count" argument, span)

        let plan = [ source; PlanOperator.Aggregate(ValueProjection average) ]

        let repository =
            Repository [| item "a" (IntegerValue 2L); item "b" (DecimalValue 3M) |]

        let! result = execute repository Limits.defaults plan
        assertRows [ [ Scalar(DecimalValue 2.5M) ] ] result

        let! badType =
            execute (Repository [| item "x" (BooleanValue true) |]) Limits.defaults plan

        assertCode DiagnosticCodes.MQ402 badType
    }

[<Fact>]
let ExternalParameters_FlowThroughFilterAndProjection () =
    task {
        let parameter = VariableName "external"

        let predicate =
            Binary(BinaryOperator.Equal, property root "Id", Variable(parameter, span), span)

        let repository = Repository [| identify "a"; identify "b" |]

        let plan =
            [ source; PlanOperator.Filter predicate; project (Variable(parameter, span)) ]

        let! result =
            PlanExecutor.execute
                repository
                Limits.defaults
                (Map.ofList [ parameter, StringValue "b" ])
                plan
                CancellationToken.None

        assertRows [ [ Scalar(StringValue "b") ] ] result
    }

[<Fact>]
let Expand_EnforcesSourceLimitAndPreservesProviderErrors () =
    task {
        let repository = Repository [| identify "root"; identify "root" |]

        let limits =
            { Limits.defaults with
                MaxSourceRows = 1
            }

        let! sourceLimit = execute repository limits [ source; project (property root "Id") ]
        assertCode DiagnosticCodes.MQ403 sourceLimit

        let failure = ProviderRejected(503, "maintenance")
        repository.SourceError <- Some failure
        let! error = execute repository limits [ source; project (property root "Id") ]
        Assert.Equal<Result<QueryResult, ExecutionError>>(Error(ExecutionError.Storage failure), error)
    }

[<Fact>]
let Cancellation_InterruptsPendingStorageCall () =
    task {
        use cancellation = new CancellationTokenSource()
        let never = TaskCompletionSource<Result<IReadOnlyList<Element>, StorageError>>()
        let mutable captured = CancellationToken.None

        let repository =
            { new IGraphRepository with
                member _.GetElementsByType(_, _, token) =
                    captured <- token
                    never.Task

                member _.GetElementsByIds(_, _) = rows [||]
                member _.GetRelations(_, _, _, _, _) = rows [||]
                member _.GetChildren(_, _, _, _) = rows [||]
                member _.GetDescendants(_, _, _, _, _) = rows [||]
            }

        let plan = [ source; project (property root "Id") ]

        let pending =
            PlanExecutor.execute repository Limits.defaults Map.empty plan cancellation.Token

        Assert.Equal(cancellation.Token, captured)
        cancellation.Cancel()
        let! result = pending.WaitAsync(TimeSpan.FromSeconds 5.0)
        assertCode DiagnosticCodes.MQ406 result
    }
