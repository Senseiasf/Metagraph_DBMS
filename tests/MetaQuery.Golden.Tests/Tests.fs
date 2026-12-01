namespace MetaQuery_Golden_Tests

open Xunit

type SmokeTests() =
    [<Fact>]
    member _.ProjectIsPresent() =
        Assert.True(true)
