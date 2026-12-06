namespace MetaQuery_Execution_Tests

open System
open System.Threading
open MetaQuery.Core
open MetaQuery.Execution
open MetaQuery.Storage.InMemory
open Xunit

module ExpressionEvaluatorTests =
    let private span =
        {
            Start = { Line = 2; Column = 3 }
            End = { Line = 2; Column = 14 }
            Length = 11
        }

    let private innerSpan =
        {
            Start = { Line = 2; Column = 6 }
            End = { Line = 2; Column = 11 }
            Length = 5
        }

    let private student = VariableName "student"

    let private element =
        {
            Id = ElementId "s-1"
            Type = ElementType "Student"
            Properties = Map.ofList [ PropertyName "Name", StringValue "Иванов" ]
            ParentId = None
        }

    let private environment =
        Environment.empty |> Environment.bind student (Binding.Element element)

    let private literal value = Literal(value, span)
    let private integer value = literal (IntegerValue value)
    let private boolean value = literal (BooleanValue value)
    let private stringLiteral value = literal (StringValue value)
    let private binary operation left right = Binary(operation, left, right, span)
    let private unary operation operand = Unary(operation, operand, span)

    let private call name args =
        FunctionCall(FunctionName name, args, span)

    let private variable = Variable(student, innerSpan)

    let private property target name =
        Property(target, PropertyName name, span)

    let private objectLiteral fields = ObjectLiteral(fields, span)

    let private expectScalar expected expression =
        Assert.Equal(Ok(Binding.Scalar expected), ExpressionEvaluator.evaluate environment expression)

    let private expectError code expectedSpan expression =
        match ExpressionEvaluator.evaluate environment expression with
        | Error diagnostic ->
            Assert.Equal(code, diagnostic.Code)
            Assert.Equal(Some expectedSpan, diagnostic.Span)
        | Ok value -> Assert.Fail($"Expected {code}, got {value}.")

    [<Fact>]
    let Properties_ReadBuiltInsAndReturnNullForAbsentProperties () =
        Assert.Equal(Ok(Binding.Element element), ExpressionEvaluator.evaluate environment variable)
        expectScalar (StringValue "s-1") (property variable "Id")
        expectScalar (StringValue "Student") (property variable "Type")
        expectScalar (StringValue "Иванов") (property variable "Name")
        expectScalar NullValue (property variable "Email")
        expectError DiagnosticCodes.MQ400 span (property (property variable "Name") "Id")
        expectError DiagnosticCodes.MQ400 span (property (integer 1L) "Id")

    [<Fact>]
    let Arithmetic_UsesCoreOperationsForAllNumericOperators () =
        expectScalar (IntegerValue 7L) (binary BinaryOperator.Add (integer 5L) (integer 2L))
        expectScalar (IntegerValue 3L) (binary BinaryOperator.Subtract (integer 5L) (integer 2L))
        expectScalar (IntegerValue 10L) (binary BinaryOperator.Multiply (integer 5L) (integer 2L))
        expectScalar (DecimalValue 2.5m) (binary BinaryOperator.Divide (integer 5L) (integer 2L))
        expectScalar (IntegerValue 1L) (binary BinaryOperator.Modulo (integer 5L) (integer 2L))

        expectScalar (DecimalValue 5.5m) (binary BinaryOperator.Add (integer 5L) (literal (DecimalValue 0.5m)))

        expectScalar (IntegerValue -5L) (unary UnaryOperator.Negate (integer 5L))
        expectScalar (DecimalValue -2.5m) (unary UnaryOperator.Negate (literal (DecimalValue 2.5m)))

    [<Fact>]
    let Arithmetic_ReturnsMQ401OnZeroOverflowAndNonNumericOperands () =
        let expected = expectError DiagnosticCodes.MQ401 span
        expected (binary BinaryOperator.Divide (integer 3L) (integer 0L))
        expected (binary BinaryOperator.Modulo (integer 3L) (integer 0L))
        expected (binary BinaryOperator.Add (integer Int64.MaxValue) (integer 1L))
        expected (unary UnaryOperator.Negate (integer Int64.MinValue))
        expected (binary BinaryOperator.Multiply (literal NullValue) (integer 2L))
        expected (binary BinaryOperator.Add (integer 2L) variable)
        expected (unary UnaryOperator.Negate (objectLiteral [ PropertyName "result", integer 1L ]))

    [<Fact>]
    let Comparisons_RespectNumericCoercionAndNullRules () =
        let equal left right = binary BinaryOperator.Equal left right
        expectScalar (BooleanValue true) (equal (integer 5L) (literal (DecimalValue 5.0m)))
        expectScalar (BooleanValue true) (equal (literal NullValue) (literal NullValue))
        expectScalar (BooleanValue false) (equal (literal NullValue) (integer 5L))
        expectScalar (BooleanValue true) (binary BinaryOperator.NotEqual (integer 5L) (literal NullValue))
        expectError DiagnosticCodes.MQ400 span (equal (integer 5L) (stringLiteral "5"))
        expectError DiagnosticCodes.MQ400 span (equal variable variable)
        expectError DiagnosticCodes.MQ400 span (equal (objectLiteral [ PropertyName "x", integer 1L ]) (integer 1L))

        for operation, left, right in
            [
                BinaryOperator.Less, 1L, 2L
                BinaryOperator.LessOrEqual, 1L, 1L
                BinaryOperator.Greater, 2L, 1L
                BinaryOperator.GreaterOrEqual, 1L, 1L
            ] do
            expectScalar (BooleanValue true) (binary operation (integer left) (integer right))
            expectScalar (BooleanValue false) (binary operation (literal NullValue) (integer right))
            expectScalar (BooleanValue false) (binary operation (integer left) (literal NullValue))

    [<Fact>]
    let Logic_RequiresBooleansOnBothSides () =
        expectScalar (BooleanValue false) (binary BinaryOperator.And (boolean false) (boolean true))
        expectScalar (BooleanValue true) (binary BinaryOperator.Or (boolean false) (boolean true))
        expectScalar (BooleanValue false) (unary UnaryOperator.Not (boolean true))
        expectError DiagnosticCodes.MQ400 span (binary BinaryOperator.And (boolean false) (integer 1L))
        expectError DiagnosticCodes.MQ400 span (binary BinaryOperator.Or (boolean true) (literal NullValue))
        expectError DiagnosticCodes.MQ400 span (unary UnaryOperator.Not (literal NullValue))

    [<Fact>]
    let Contains_UsesOrdinalStringsAndHandlesNullSource () =
        let contains source substring = call "contains" [ source; substring ]
        expectScalar (BooleanValue true) (contains (stringLiteral "Иванов") (stringLiteral "ван"))
        expectScalar (BooleanValue false) (contains (stringLiteral "Иванов") (stringLiteral "ВАН"))
        expectScalar (BooleanValue true) (contains (stringLiteral "") (stringLiteral ""))
        expectScalar (BooleanValue false) (contains (literal NullValue) (stringLiteral "x"))
        expectError DiagnosticCodes.MQ400 span (contains (stringLiteral "x") (literal NullValue))
        expectError DiagnosticCodes.MQ400 span (contains (integer 1L) (stringLiteral "x"))
        expectError DiagnosticCodes.MQ400 span (contains (literal NullValue) (integer 1L))

    [<Theory>]
    [<InlineData("2026-06-01T12:34:56.1234567+03:00", "2026-06-01T12:34:56.1234567+03:00")>]
    [<InlineData("2026-06-01T12:34:56Z", "2026-06-01T12:34:56.0000000+00:00")>]
    [<InlineData("2026-06-01T12:34:56", "2026-06-01T12:34:56.0000000+00:00")>]
    let DateTime_ParsesIsoTimestampsAndPreservesOffset (input: string) (expected: string) =
        match ExpressionEvaluator.evaluate environment (call "dateTime" [ stringLiteral input ]) with
        | Ok(Binding.Scalar(DateTimeValue value)) -> Assert.Equal(expected, value.ToString("O"))
        | other -> Assert.Fail($"Expected a dateTime value, got {other}.")

    [<Theory>]
    [<InlineData("2026-02-30T12:00:00Z")>]
    [<InlineData("06/01/2026 12:34:56")>]
    [<InlineData("2026-06-01T12:34:56.Z")>]
    [<InlineData("2026-06-01T12:34:56+3:00")>]
    [<InlineData("2026-06-01T12:34:56.1-3:00")>]
    let DateTime_RejectsInvalidOrNonIsoInput (input: string) =
        expectError DiagnosticCodes.MQ400 span (call "dateTime" [ stringLiteral input ])

    [<Fact>]
    let DateTime_RejectsWrongArgumentType () =
        expectError DiagnosticCodes.MQ400 span (call "dateTime" [ literal NullValue ])

    [<Fact>]
    let NestedFailure_PreservesTheInnerExpressionSpan () =
        let division = Binary(BinaryOperator.Divide, integer 1L, integer 0L, innerSpan)
        let outer = binary BinaryOperator.Add (integer 3L) division
        expectError DiagnosticCodes.MQ401 innerSpan outer

    [<Fact>]
    let Projection_ProducesNestedObjectsInFieldOrder () =
        task {
            let graph =
                {
                    Elements = Map.ofList [ element.Id, element ]
                    Relations = []
                }

            let repository = InMemoryGraphRepository(graph)

            let person =
                objectLiteral
                    [
                        PropertyName "identity", objectLiteral [ PropertyName "id", property variable "Id" ]
                        PropertyName "email", property variable "Email"
                        PropertyName "active", boolean true
                    ]

            let plan =
                [
                    PlanOperator.Source(student, element.Type)
                    PlanOperator.Project(ObjectProjection [ PropertyName "person", person ])
                ]

            let! result =
                PlanExecutor.execute repository Limits.defaults Map.empty plan CancellationToken.None

            let expectedPerson =
                QueryValue.Object
                    [
                        PropertyName "identity", QueryValue.Object [ PropertyName "id", Scalar(StringValue "s-1") ]
                        PropertyName "email", Scalar NullValue
                        PropertyName "active", Scalar(BooleanValue true)
                    ]

            let expected =
                {
                    Columns = [ ColumnName "person" ]
                    Rows = [ [ expectedPerson ] ]
                }

            Assert.Equal(Ok expected, result)
        }
