namespace MetaQuery_Storage_Tests

open System.IO
open MetaQuery.Core
open MetaQuery.Storage.InMemory
open Xunit

module private Fixtures =
    let load name =
        let path = Path.Combine(__SOURCE_DIRECTORY__, "../../examples", name)

        match FixtureLoader.load path with
        | Ok fixture -> fixture
        | Error message -> failwith message

type InMemoryContract() =
    inherit RepositoryContract(fun fixtureName -> InMemoryGraphRepository(Fixtures.load fixtureName) :> IGraphRepository)

    [<Fact>]
    member _.FixtureLoader_ReadsElementsAndRelations() =
        let fixture = Fixtures.load "graph.fixture.json"

        Assert.Equal(19, fixture.Snapshot.Elements.Count)
        Assert.Equal(9, fixture.Snapshot.Relations.Length)
        Assert.Equal(19, fixture.ElementOrder.Length)
