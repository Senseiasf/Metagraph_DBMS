namespace MetaQuery.Core.Tests

open MetaQuery.Core
open Xunit

module LimitsTests =
    [<Fact>]
    let Defaults_MatchTheArchitecture () =
        let expected =
            {
                MaxQueryChars = 20_000
                MaxAstDepth = 64
                MaxSourceRows = 10_000
                MaxDescendantDepth = 32
                NavigationBatchSize = 200
                MaxRows = 1_000
                ExecutionTimeoutSeconds = 10
                MaxRequestBodyBytes = 65_536
                MaxParameters = 32
            }

        Assert.Equal<Limits>(expected, Limits.defaults)
        Assert.Equal<Result<Limits, string list>>(Ok expected, Limits.validate Limits.defaults)

    [<Fact>]
    let Validate_AcceptsOneForEveryLimit () =
        let minimum =
            {
                MaxQueryChars = 1
                MaxAstDepth = 1
                MaxSourceRows = 1
                MaxDescendantDepth = 1
                NavigationBatchSize = 1
                MaxRows = 1
                ExecutionTimeoutSeconds = 1
                MaxRequestBodyBytes = 1
                MaxParameters = 1
            }

        Assert.Equal<Result<Limits, string list>>(Ok minimum, Limits.validate minimum)

    [<Theory>]
    [<InlineData(0)>]
    [<InlineData(-1)>]
    let Validate_ReportsEveryNonPositiveLimit (value: int) =
        let invalid =
            {
                MaxQueryChars = value
                MaxAstDepth = value
                MaxSourceRows = value
                MaxDescendantDepth = value
                NavigationBatchSize = value
                MaxRows = value
                ExecutionTimeoutSeconds = value
                MaxRequestBodyBytes = value
                MaxParameters = value
            }

        let expected =
            [
                "MaxQueryChars"
                "MaxAstDepth"
                "MaxSourceRows"
                "MaxDescendantDepth"
                "NavigationBatchSize"
                "MaxRows"
                "ExecutionTimeoutSeconds"
                "MaxRequestBodyBytes"
                "MaxParameters"
            ]

        Assert.Equal<Result<Limits, string list>>(Error expected, Limits.validate invalid)
