namespace MetaQuery.Core.Tests

open System
open MetaQuery.Core
open Xunit

module ValueOpsTests =
    let private typeSamples =
        [
            StringValue "student"
            IntegerValue 2L
            DecimalValue 2m
            BooleanValue true
            DateTimeValue(DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero))
            NullValue
        ]

    [<Fact>]
    let Compare_AllTypePairs () =
        for left in typeSamples do
            for right in typeSamples do
                let expected =
                    match left, right with
                    | NullValue, NullValue -> Ok 0
                    | NullValue, _ -> Ok 1
                    | _, NullValue -> Ok -1
                    | IntegerValue _, DecimalValue _
                    | DecimalValue _, IntegerValue _ -> Ok 0
                    | _ when left = right -> Ok 0
                    | _ -> Error ValueOperationError.IncompatibleTypes

                Assert.Equal<Result<int, ValueOperationError>>(expected, ValueOps.tryCompare left right)

    [<Fact>]
    let Compare_UsesOrdinalStringsAndComparesDateTimeInstants () =
        let utc = DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)
        let shifted = utc.ToOffset(TimeSpan.FromHours(3.0))

        match ValueOps.tryCompare (StringValue "Z") (StringValue "a") with
        | Ok comparison -> Assert.True(comparison < 0)
        | Error error -> Assert.Fail(sprintf "String comparison returned %A" error)

        Assert.Equal<Result<int, ValueOperationError>>(
            Ok 0,
            ValueOps.tryCompare (DateTimeValue utc) (DateTimeValue shifted)
        )

        Assert.Equal<Result<int, ValueOperationError>>(
            Ok -1,
            ValueOps.tryCompare (IntegerValue Int64.MaxValue) (DecimalValue 9223372036854775807.1m)
        )

    [<Fact>]
    let CompareOrder_EvaluatesEachOperator () =
        let left = IntegerValue 4L
        let equalRight = DecimalValue 4m
        let largerRight = DecimalValue 4.1m

        let cases =
            [
                OrderComparison.Less, false, true
                OrderComparison.LessOrEqual, true, true
                OrderComparison.Greater, false, false
                OrderComparison.GreaterOrEqual, true, false
            ]

        for operation, whenEqual, whenLess in cases do
            Assert.Equal<Result<bool, ValueOperationError>>(
                Ok whenEqual,
                ValueOps.tryCompareOrder operation left equalRight
            )

            Assert.Equal<Result<bool, ValueOperationError>>(
                Ok whenLess,
                ValueOps.tryCompareOrder operation left largerRight
            )

        Assert.Equal<Result<bool, ValueOperationError>>(
            Error ValueOperationError.IncompatibleTypes,
            ValueOps.tryCompareOrder OrderComparison.Less (StringValue "4") left
        )

    [<Fact>]
    let NullSemantics_EqualityOrderingAndSorting () =
        let operators =
            [
                OrderComparison.Less
                OrderComparison.LessOrEqual
                OrderComparison.Greater
                OrderComparison.GreaterOrEqual
            ]

        let value = IntegerValue 5L
        Assert.Equal<Result<int, ValueOperationError>>(Ok 0, ValueOps.tryCompare NullValue NullValue)
        Assert.Equal<Result<int, ValueOperationError>>(Ok 1, ValueOps.tryCompare NullValue value)
        Assert.Equal<Result<int, ValueOperationError>>(Ok -1, ValueOps.tryCompare value NullValue)

        for operation in operators do
            for sample in typeSamples do
                Assert.Equal<Result<bool, ValueOperationError>>(
                    Ok false,
                    ValueOps.tryCompareOrder operation NullValue sample
                )

                Assert.Equal<Result<bool, ValueOperationError>>(
                    Ok false,
                    ValueOps.tryCompareOrder operation sample NullValue
                )

    [<Fact>]
    let Arithmetic_AllNumericPairs () =
        let cases =
            [
                ArithmeticOperation.Add, IntegerValue 8L, 8m
                ArithmeticOperation.Subtract, IntegerValue 2L, 2m
                ArithmeticOperation.Multiply, IntegerValue 15L, 15m
                ArithmeticOperation.Divide, DecimalValue(5m / 3m), 5m / 3m
                ArithmeticOperation.Modulo, IntegerValue 2L, 2m
            ]

        for operation, integerResult, decimalResult in cases do
            Assert.Equal<Result<PropertyValue, ValueOperationError>>(
                Ok integerResult,
                ValueOps.tryArithmetic operation (IntegerValue 5L) (IntegerValue 3L)
            )

            for left, right in
                [
                    IntegerValue 5L, DecimalValue 3m
                    DecimalValue 5m, IntegerValue 3L
                    DecimalValue 5m, DecimalValue 3m
                ] do
                Assert.Equal<Result<PropertyValue, ValueOperationError>>(
                    Ok(DecimalValue decimalResult),
                    ValueOps.tryArithmetic operation left right
                )

    [<Fact>]
    let Arithmetic_RejectsEveryNonNumericTypePair () =
        let operators =
            [
                ArithmeticOperation.Add
                ArithmeticOperation.Subtract
                ArithmeticOperation.Multiply
                ArithmeticOperation.Divide
                ArithmeticOperation.Modulo
            ]

        for operation in operators do
            for left in typeSamples do
                for right in typeSamples do
                    match left, right with
                    | (IntegerValue _ | DecimalValue _), (IntegerValue _ | DecimalValue _) -> ()
                    | _ ->
                        Assert.Equal<Result<PropertyValue, ValueOperationError>>(
                            Error ValueOperationError.IncompatibleTypes,
                            ValueOps.tryArithmetic operation left right
                        )

    [<Fact>]
    let Divide_IntegersYieldDecimal () =
        Assert.Equal<Result<PropertyValue, ValueOperationError>>(
            Ok(DecimalValue 2.5m),
            ValueOps.tryArithmetic ArithmeticOperation.Divide (IntegerValue 5L) (IntegerValue 2L)
        )

    [<Fact>]
    let DivisionAndModulo_ByZeroReturnError () =
        for operation in [ ArithmeticOperation.Divide; ArithmeticOperation.Modulo ] do
            for left in [ IntegerValue 5L; DecimalValue 5.5m ] do
                for right in [ IntegerValue 0L; DecimalValue 0m ] do
                    Assert.Equal<Result<PropertyValue, ValueOperationError>>(
                        Error ValueOperationError.DivisionByZero,
                        ValueOps.tryArithmetic operation left right
                    )

    [<Fact>]
    let Arithmetic_OverflowAndBoundaryResults () =
        let intMin = IntegerValue Int64.MinValue
        let intMax = IntegerValue Int64.MaxValue
        let decimalMax = DecimalValue Decimal.MaxValue

        for operation, left, right in
            [
                ArithmeticOperation.Add, intMax, IntegerValue 1L
                ArithmeticOperation.Subtract, intMin, IntegerValue 1L
                ArithmeticOperation.Multiply, intMin, IntegerValue -1L
                ArithmeticOperation.Add, decimalMax, IntegerValue 1L
                ArithmeticOperation.Multiply, decimalMax, DecimalValue 2m
            ] do
            Assert.Equal<Result<PropertyValue, ValueOperationError>>(
                Error ValueOperationError.Overflow,
                ValueOps.tryArithmetic operation left right
            )

        Assert.Equal<Result<PropertyValue, ValueOperationError>>(
            Ok(IntegerValue 0L),
            ValueOps.tryArithmetic ArithmeticOperation.Modulo intMin (IntegerValue -1L)
        )

        Assert.Equal<Result<PropertyValue, ValueOperationError>>(
            Ok(DecimalValue 9223372036854775808m),
            ValueOps.tryArithmetic ArithmeticOperation.Divide intMin (IntegerValue -1L)
        )
