namespace MetaQuery_Storage_Tests

open System.Threading
open MetaQuery.Core
open Xunit

[<AbstractClass>]
type RepositoryContract(createRepository: string -> IGraphRepository) =
    let mainGraph () = createRepository "graph.fixture.json"

    let cycleGraph () =
        createRepository "tests/cycle.fixture.json"

    let student = ElementType "Student"
    let enrollment = RelationType "ENROLLED_IN"
    let department = ElementId "dep-1"
    let cancellation = CancellationToken.None
    let page = PageLimit 10

    let readItems result =
        match result with
        | Ok items -> Seq.toList items
        | Error error -> failwithf "Unexpected storage error: %A" error

    let expectLimit name value =
        function
        | Error(LimitExceeded(actualName, actualValue)) ->
            Assert.Equal<string>(name, actualName)
            Assert.Equal<int>(value, actualValue)
        | result -> Assert.Fail(sprintf "Expected limit %s=%d, got %A" name value result)

    [<Fact>]
    member _.GetElementsByType_PreservesFixtureOrder() =
        task {
            let! result = (mainGraph ()).GetElementsByType(student, page, cancellation)
            let ids = result |> readItems |> List.map _.Id

            Assert.Equal<ElementId list>([ for index in 1..6 -> ElementId $"s-{index}" ], ids)
        }

    [<Fact>]
    member _.GetElementsByIds_ReturnsOnlyRequestedElementsInFixtureOrder() =
        task {
            let requested = [| ElementId "s-4"; ElementId "missing"; ElementId "s-1" |]
            let! result = (mainGraph ()).GetElementsByIds(requested, cancellation)
            let ids = result |> readItems |> List.map _.Id

            Assert.Equal<ElementId list>([ ElementId "s-1"; ElementId "s-4" ], ids)
        }

    [<Fact>]
    member _.GetRelations_FiltersDirectionAndType() =
        task {
            let repo = mainGraph ()
            let students = [| ElementId "s-4"; ElementId "s-1"; ElementId "s-3" |]
            let discipline = [| ElementId "d-1" |]

            let expected =
                [ for id in [ "s-1"; "s-3"; "s-4" ] -> ElementId id, ElementId "d-1" ]

            let! outgoing =
                repo.GetRelations(students, Some enrollment, Direction.Outgoing, page, cancellation)

            let! incoming =
                repo.GetRelations(discipline, Some enrollment, Direction.Incoming, page, cancellation)

            let! any =
                repo.GetRelations(
                    Array.append discipline students,
                    Some enrollment,
                    Direction.AnyDirection,
                    page,
                    cancellation
                )

            let! wrongDirection =
                repo.GetRelations(discipline, Some enrollment, Direction.Outgoing, page, cancellation)

            let! wrongType =
                repo.GetRelations(
                    students,
                    Some(RelationType "USES_PROCESSOR"),
                    Direction.AnyDirection,
                    page,
                    cancellation
                )

            let relationIds = outgoing |> readItems |> List.map _.Id
            Assert.Equal(relationIds.Length, Set.count (Set.ofList relationIds))

            for result in [ outgoing; incoming; any ] do
                let relations = readItems result

                Assert.Equal<(ElementId * ElementId) list>(
                    expected,
                    relations |> List.map (fun link -> link.From, link.To)
                )

                Assert.Equal<RelationId list>(relationIds, relations |> List.map _.Id)

            Assert.Empty(readItems wrongDirection)
            Assert.Empty(readItems wrongType)
        }

    [<Fact>]
    member _.GetChildrenAndDescendants_FilterByType() =
        task {
            let repo = mainGraph ()
            let expected = [ ElementId "s-1"; ElementId "s-2"; ElementId "s-3" ]
            let! children = repo.GetChildren([| department |], Some student, page, cancellation)

            let! descendants =
                repo.GetDescendants(department, Some student, 1, page, cancellation)

            let! excluded =
                repo.GetChildren([| department |], Some(ElementType "Department"), page, cancellation)

            Assert.Equal<ElementId list>(expected, children |> readItems |> List.map _.Id)
            Assert.Equal<ElementId list>(expected, descendants |> readItems |> List.map _.Id)
            Assert.Empty(readItems excluded)
        }

    [<Fact>]
    member _.GetDescendants_StopsOnCyclesWithoutReturningRoot() =
        task {
            let! result =
                (cycleGraph ()).GetDescendants(ElementId "cycle-a", None, 10, page, cancellation)

            Assert.Equal<ElementId list>(
                [ ElementId "cycle-b"; ElementId "cycle-c" ],
                result |> readItems |> List.map _.Id
            )
        }

    [<Fact>]
    member _.GetDescendants_ReturnsDepthLimitError() =
        task {
            let! result =
                (cycleGraph ()).GetDescendants(ElementId "cycle-a", None, 1, page, cancellation)

            expectLimit "MaxDescendantDepth" 1 result
        }

    [<Fact>]
    member _.PageLimit_ReturnsErrorWithoutPartialResults() =
        task {
            let repo = mainGraph ()
            let limit = PageLimit 1
            let! elements = repo.GetElementsByType(student, limit, cancellation)
            let! exactPage = repo.GetElementsByType(student, PageLimit 6, cancellation)
            let! invalid = repo.GetElementsByType(student, PageLimit 0, cancellation)

            let! relations =
                repo.GetRelations([| ElementId "d-1" |], None, Direction.Incoming, limit, cancellation)

            let! children = repo.GetChildren([| department |], None, limit, cancellation)
            let! descendants = repo.GetDescendants(department, None, 1, limit, cancellation)

            Assert.Equal(6, (readItems exactPage).Length)
            expectLimit "PageLimit" 0 invalid
            expectLimit "PageLimit" 1 elements
            expectLimit "PageLimit" 1 relations
            expectLimit "PageLimit" 1 children
            expectLimit "PageLimit" 1 descendants
        }
