namespace MetaQuery_Storage_Tests

open System
open System.Collections
open System.Collections.Generic
open System.IO
open System.Threading
open System.Threading.Tasks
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
    inherit
        RepositoryContract(fun fixtureName -> InMemoryGraphRepository(Fixtures.load fixtureName) :> IGraphRepository)

    [<Fact>]
    member _.FixtureLoader_ReadsElementsAndRelations() =
        let fixture = Fixtures.load "graph.fixture.json"

        Assert.Equal(19, fixture.Snapshot.Elements.Count)
        Assert.Equal(9, fixture.Snapshot.Relations.Length)
        Assert.Equal(19, fixture.ElementOrder.Length)

    [<Fact>]
    member _.GetElementsByIds_StopsEnumeratingWhenCancelled() =
        task {
            use cancellation = new CancellationTokenSource()
            let mutable reads = 0

            let ids =
                seq {
                    for index in 1..6 do
                        reads <- reads + 1

                        if index = 1 then
                            cancellation.Cancel()

                        yield ElementId $"s-{index}"
                }

            let input =
                { new IReadOnlyList<ElementId> with
                    member _.Count = 6

                    member _.Item
                        with get index = ElementId $"s-{index + 1}"

                    member _.GetEnumerator() = ids.GetEnumerator()
                  interface IEnumerable with
                      member _.GetEnumerator() = (ids :> IEnumerable).GetEnumerator()
                }

            let repository =
                InMemoryGraphRepository(Fixtures.load "graph.fixture.json") :> IGraphRepository

            let! _ =
                Assert.ThrowsAnyAsync<OperationCanceledException>(
                    Func<Task>(fun () -> repository.GetElementsByIds(input, cancellation.Token) :> Task)
                )

            Assert.Equal(1, reads)
        }
