namespace MetaQuery_Storage_Tests

open System
open System.IO
open System.Threading
open MetaQuery.Core
open MetaQuery.Storage.InMemory
open Xunit

module private Fixtures =
    let load name =
        let path = Path.Combine(__SOURCE_DIRECTORY__, "../../examples", name)

        match FixtureLoader.load path with
        | Ok fixture -> fixture
        | Error message -> failwith message

    let repository name = InMemoryGraphRepository(load name)

    let elements result =
        match result with
        | Ok values -> values |> Seq.toList
        | Error error -> failwithf "Unexpected storage error: %A" error

module StorageTests =
    [<Fact>]
    let FixtureLoader_ReadsElementsAndRelations () =
        let fixture = Fixtures.load "graph.fixture.json"

        Assert.Equal(19, fixture.Snapshot.Elements.Count)
        Assert.Equal(9, fixture.Snapshot.Relations.Length)
        Assert.Equal(19, fixture.ElementOrder.Length)

    [<Fact>]
    let Repository_GetElementsByType_PreservesFixtureOrder () =
        let repository = Fixtures.repository "graph.fixture.json" :> IGraphRepository
        let students =
            repository.GetElementsByType(ElementType "Student", PageLimit 10, CancellationToken.None).Result
            |> Fixtures.elements

        Assert.Equal(6, students.Length)
        Assert.Equal(ElementId "s-1", students.Head.Id)
        Assert.Equal(ElementId "s-6", students[5].Id)

    [<Fact>]
    let Repository_GetElementsByIds_ReturnsOnlyRequestedElements () =
        let repository = Fixtures.repository "graph.fixture.json" :> IGraphRepository
        let ids = [| ElementId "s-4"; ElementId "missing" |]
        let students = repository.GetElementsByIds(ids, CancellationToken.None).Result |> Fixtures.elements

        Assert.Equal<Element list>([ { students.Head with Id = ElementId "s-4" } ], students)

    [<Fact>]
    let Repository_GetRelations_FiltersDirectionAndType () =
        let repository = Fixtures.repository "graph.fixture.json" :> IGraphRepository
        let relations =
            repository.GetRelations(
                [| ElementId "s-1"; ElementId "s-3"; ElementId "s-4" |],
                Some(RelationType "ENROLLED_IN"),
                Direction.Outgoing,
                PageLimit 10,
                CancellationToken.None
            ).Result
            |> Fixtures.elements

        Assert.Equal(3, relations.Length)
        Assert.All(relations, fun relation -> Assert.Equal(RelationType "ENROLLED_IN", relation.Type))

    [<Fact>]
    let Repository_GetChildrenAndDescendants_RespectTypeAndDepth () =
        let repository = Fixtures.repository "graph.fixture.json" :> IGraphRepository
        let children =
            repository.GetChildren([| ElementId "dep-1" |], Some(ElementType "Student"), PageLimit 10, CancellationToken.None).Result
            |> Fixtures.elements

        let descendants =
            repository.GetDescendants(ElementId "dep-1", Some(ElementType "Student"), 1, PageLimit 10, CancellationToken.None).Result
            |> Fixtures.elements

        Assert.Equal(3, children.Length)
        Assert.Equal(3, descendants.Length)
        Assert.DoesNotContain(descendants, fun element -> element.Id = ElementId "dep-1")

    [<Fact>]
    let Repository_GetDescendants_StopsOnCycles () =
        let repository = Fixtures.repository "tests/cycle.fixture.json" :> IGraphRepository
        let descendants =
            repository.GetDescendants(ElementId "cycle-a", None, 10, PageLimit 10, CancellationToken.None).Result
            |> Fixtures.elements

        Assert.Equal<ElementId list>([ ElementId "cycle-b"; ElementId "cycle-c" ], descendants |> List.map _.Id)

    [<Fact>]
    let Repository_RejectsNonPositivePageLimit () =
        let repository = Fixtures.repository "graph.fixture.json" :> IGraphRepository
        let result = repository.GetElementsByType(ElementType "Student", PageLimit 0, CancellationToken.None).Result

        match result with
        | Error(LimitExceeded("PageLimit", 0)) -> ()
        | other -> Assert.Fail(sprintf "Expected PageLimit error, got %A" other)
