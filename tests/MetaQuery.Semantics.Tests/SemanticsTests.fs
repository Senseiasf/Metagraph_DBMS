namespace MetaQuery.Semantics.Tests

open MetaQuery.Core
open MetaQuery.Semantics
open Xunit

module SemanticsTests =
    let private span line startColumn endColumn =
        {
            Start = { Line = line; Column = startColumn }
            End = { Line = line; Column = endColumn }
            Length = endColumn - startColumn
        }

    let private student = VariableName "s"
    let private studentType = ElementType "Student"

    let private firstClause =
        ForClause(student, RootElements(studentType, span 1 11 30), span 1 1 30)

    let private courseFilter variable =
        let course =
            Property(Variable(variable, span 2 7 9), PropertyName "Course", span 2 7 16)

        Binary(BinaryOperator.Equal, course, Literal(IntegerValue 2L, span 2 19 20), span 2 7 20)

    let private projection =
        ObjectProjection
            [
                PropertyName "id", Property(Variable(student, span 3 14 16), PropertyName "Id", span 3 14 19)
                PropertyName "name", Property(Variable(student, span 3 27 29), PropertyName "Name", span 3 27 34)
            ]

    let private studentsCourse =
        {
            Prolog = []
            Clauses = [ firstClause ]
            Where = Some(courseFilter student)
            OrderBy = []
            Return = projection, span 3 8 36
            Limit = None
            Offset = None
            Span =
                {
                    Start = { Line = 1; Column = 1 }
                    End = { Line = 3; Column = 36 }
                    Length = 85
                }
        }

    let private validate query =
        match SemanticValidator.validate query with
        | Ok validated -> validated
        | Error diagnostics -> failwithf "Expected a validated query, got %A" diagnostics

    let private assertDiagnostic expectedCode expectedSpan (result: Result<ValidatedQuery, Diagnostic list>) =
        match result with
        | Ok query -> Assert.Fail(sprintf "Expected a diagnostic, got %A" query)
        | Error diagnostics ->
            let diagnostic = Assert.Single diagnostics
            Assert.Equal<DiagnosticCode>(expectedCode, diagnostic.Code)
            Assert.Equal<DiagnosticSeverity>(DiagnosticSeverity.Error, diagnostic.Severity)
            Assert.Equal<SourceSpan option>(expectedSpan, diagnostic.Span)

    let private expectDiagnostic expectedCode expectedSpan query =
        SemanticValidator.validate query
        |> assertDiagnostic expectedCode (Some expectedSpan)

    [<Fact>]
    let ElementAlias_CanBeUsedAsANavigationOrigin () =
        let alias = VariableName "a"
        let child = VariableName "c"
        let reference = Variable(student, span 2 11 13)
        let childSource = Step(alias, Axis.Children, None, span 3 11 23)

        let query =
            { studentsCourse with
                Clauses =
                    [
                        firstClause
                        LetClause(alias, reference, span 2 1 13)
                        ForClause(child, childSource, span 3 1 23)
                    ]
                Where = None
            }

        let validated = validate query
        Assert.Equal<VariableKind>(VariableKind.ElementVar, validated.VariableKinds[alias])

        Assert.Equal<LogicalPlan>(
            [
                PlanOperator.Source(student, studentType)
                PlanOperator.Compute(alias, reference)
                PlanOperator.Expand(child, alias, Axis.Children, None)
                PlanOperator.Project projection
            ],
            Planner.plan validated
        )

    [<Fact>]
    let ReturningAnElementThroughAliases_ReportsTheReturnedVariable () =
        let firstAlias = VariableName "a"
        let secondAlias = VariableName "b"
        let returnSpan = span 4 8 10

        let query =
            { studentsCourse with
                Clauses =
                    [
                        firstClause
                        LetClause(firstAlias, Variable(student, span 2 11 13), span 2 1 13)
                        LetClause(secondAlias, Variable(firstAlias, span 3 11 13), span 3 1 13)
                    ]
                Where = None
                Return = ValueProjection(Variable(secondAlias, returnSpan)), span 4 1 10
            }

        expectDiagnostic DiagnosticCodes.MQ309 returnSpan query

    [<Fact>]
    let StudentsCourse_ValidatesAndPlansSourceFilterAndProject () =
        let validated = validate studentsCourse

        let expected =
            [
                PlanOperator.Source(student, studentType)
                PlanOperator.Filter(courseFilter student)
                PlanOperator.Project projection
            ]

        Assert.Equal<QueryAst>(studentsCourse, validated.Ast)

        Assert.Equal<Map<VariableName, VariableKind>>(
            Map.ofList [ student, VariableKind.ElementVar ],
            validated.VariableKinds
        )

        Assert.False validated.IsAggregate
        Assert.Equal<LogicalPlan>(expected, Planner.plan validated)

    [<Fact>]
    let WithoutWhere_PlanHasNoFilter () =
        let validated = validate { studentsCourse with Where = None }

        let expected =
            [ PlanOperator.Source(student, studentType); PlanOperator.Project projection ]

        Assert.Equal<LogicalPlan>(expected, Planner.plan validated)

    [<Fact>]
    let UnknownVariable_ReportsSpanOfVariableOnly () =
        let query =
            { studentsCourse with
                Where = Some(courseFilter (VariableName "c"))
            }

        expectDiagnostic DiagnosticCodes.MQ300 (span 2 7 9) query

    [<Fact>]
    let UnknownVariable_IsFoundInNestedProjection () =
        let missing = span 3 22 24
        let reference = Variable(VariableName "c", missing)
        let nested = ObjectLiteral([ PropertyName "id", reference ], span 3 16 26)
        let output = ObjectProjection [ PropertyName "item", nested ]

        let query =
            { studentsCourse with
                Return = output, span 3 8 28
            }

        expectDiagnostic DiagnosticCodes.MQ300 missing query

    [<Fact>]
    let DuplicateForBinding_ReportsSecondDeclaration () =
        let secondSpan = span 2 1 33

        let second =
            ForClause(student, RootElements(ElementType "Discipline", span 2 11 33), secondSpan)

        let query =
            { studentsCourse with
                Clauses = [ firstClause; second ]
            }

        expectDiagnostic DiagnosticCodes.MQ301 secondSpan query

    [<Fact>]
    let LetBinding_IsNotInScopeInItsOwnExpression () =
        let name = VariableName "n"
        let reference = span 2 11 13
        let second = LetClause(name, Variable(name, reference), span 2 1 13)

        let query =
            { studentsCourse with
                Clauses = [ firstClause; second ]
            }

        expectDiagnostic DiagnosticCodes.MQ300 reference query

    [<Fact>]
    let RootNavigation_ReportsInvalidFirstSource () =
        let sourceSpan = span 1 11 23
        let source = Step(VariableName "x", Axis.Children, None, sourceSpan)

        let query =
            { studentsCourse with
                Clauses = [ ForClause(student, source, span 1 1 23) ]
            }

        expectDiagnostic DiagnosticCodes.MQ200 sourceSpan query

    [<Fact>]
    let EmptyClauses_ReportsMissingRootSource () =
        let query = { studentsCourse with Clauses = [] }
        expectDiagnostic DiagnosticCodes.MQ200 query.Span query

    [<Fact>]
    let NavigationAndLet_PlanPreservesClauseAndPagingOrder () =
        let discipline = VariableName "d"
        let child = VariableName "c"
        let descendant = VariableName "x"
        let course = VariableName "course"
        let bindCourse = Literal(IntegerValue 2L, span 3 16 17)

        let sort =
            {
                Expression = Variable(course, span 7 10 17)
                Descending = true
                Span = span 7 10 28
            }

        let query =
            { studentsCourse with
                Clauses =
                    [
                        firstClause
                        ForClause(
                            discipline,
                            Step(student, Axis.Outgoing, Some "EnrolledIn", span 2 11 42),
                            span 2 1 42
                        )
                        LetClause(course, bindCourse, span 3 1 17)
                        ForClause(child, Step(discipline, Axis.Children, None, span 4 11 23), span 4 1 23)
                        ForClause(descendant, Step(child, Axis.Descendants, Some "Note", span 5 11 35), span 5 1 35)
                    ]
                OrderBy = [ sort ]
                Limit = Some(5, span 9 1 8)
                Offset = Some(2, span 10 1 9)
            }

        let validated = validate query

        let expected =
            [
                PlanOperator.Source(student, studentType)
                PlanOperator.Expand(discipline, student, Axis.Outgoing, Some "EnrolledIn")
                PlanOperator.Compute(course, bindCourse)
                PlanOperator.Expand(child, discipline, Axis.Children, None)
                PlanOperator.Expand(descendant, child, Axis.Descendants, Some "Note")
                PlanOperator.Filter(courseFilter student)
                PlanOperator.Sort [ sort ]
                PlanOperator.Project projection
                PlanOperator.Offset 2
                PlanOperator.Limit 5
            ]

        Assert.Equal<LogicalPlan>(expected, Planner.plan validated)
        Assert.Equal<VariableKind>(VariableKind.ScalarVar, validated.VariableKinds[course])
        Assert.Equal<VariableKind>(VariableKind.ElementVar, validated.VariableKinds[descendant])

    [<Fact>]
    let IndependentForSources_EachProduceASourceInClauseOrder () =
        let discipline = VariableName "d"
        let disciplineType = ElementType "Discipline"

        let second =
            ForClause(discipline, RootElements(disciplineType, span 2 11 33), span 2 1 33)

        let query =
            { studentsCourse with
                Clauses = [ firstClause; second ]
                Where = None
            }

        let expected =
            [
                PlanOperator.Source(student, studentType)
                PlanOperator.Source(discipline, disciplineType)
                PlanOperator.Project projection
            ]

        Assert.Equal<LogicalPlan>(expected, query |> validate |> Planner.plan)

    [<Fact>]
    let AggregateProjection_ProducesAggregateBeforePaging () =
        let callSpan = span 3 17 26

        let call =
            FunctionCall(FunctionName "count", [ Variable(student, span 3 23 25) ], callSpan)

        let output = ObjectProjection [ PropertyName "total", call ]

        let query =
            { studentsCourse with
                Return = output, span 3 8 28
                Offset = Some(1, span 4 1 9)
            }

        let validated = validate query

        let expected =
            [
                PlanOperator.Source(student, studentType)
                PlanOperator.Filter(courseFilter student)
                PlanOperator.Aggregate output
                PlanOperator.Offset 1
            ]

        Assert.True validated.IsAggregate
        Assert.Equal<LogicalPlan>(expected, Planner.plan validated)

    [<Fact>]
    let ArithmeticInsideEquality_IsPreservedInFilter () =
        let arithmeticSpan = span 2 7 12
        let one = Literal(IntegerValue 1L, span 2 7 8)
        let two = Literal(IntegerValue 2L, span 2 11 12)
        let arithmetic = Binary(BinaryOperator.Add, one, two, arithmeticSpan)
        let expected = Literal(IntegerValue 3L, span 2 15 16)
        let predicate = Binary(BinaryOperator.Equal, arithmetic, expected, span 2 7 16)

        let query =
            { studentsCourse with
                Where = Some predicate
            }

        let expected =
            [
                PlanOperator.Source(student, studentType)
                PlanOperator.Filter predicate
                PlanOperator.Project projection
            ]

        Assert.Equal<LogicalPlan>(expected, query |> validate |> Planner.plan)

    [<Fact>]
    let UnknownFunction_ReportsTheCallSpan () =
        let callSpan = span 3 8 18
        let call = FunctionCall(FunctionName "unknown", [], callSpan)

        let query =
            { studentsCourse with
                Return = ValueProjection call, span 3 1 18
            }

        expectDiagnostic DiagnosticCodes.MQ302 callSpan query

    [<Fact>]
    let InvalidFunctionArity_ReportsTheCallSpan () =
        let callSpan = span 3 8 21

        let call =
            FunctionCall(FunctionName "contains", [ Literal(StringValue "x", span 3 17 20) ], callSpan)

        let query =
            { studentsCourse with
                Return = ValueProjection call, span 3 1 21
            }

        expectDiagnostic DiagnosticCodes.MQ303 callSpan query

    [<Fact>]
    let ScalarNavigationOrigin_ReportsTheSourceSpan () =
        let scalar = VariableName "n"
        let sourceSpan = span 3 11 23

        let scalarBinding =
            LetClause(scalar, Literal(IntegerValue 2L, span 2 11 12), span 2 1 12)

        let step =
            ForClause(VariableName "c", Step(scalar, Axis.Children, None, sourceSpan), span 3 1 23)

        let query =
            { studentsCourse with
                Clauses = [ firstClause; scalarBinding; step ]
            }

        expectDiagnostic DiagnosticCodes.MQ304 sourceSpan query

    [<Theory>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    let IncompatibleLiteralOperands_ReportTheBinarySpan arithmetic =
        let operator =
            if arithmetic then
                BinaryOperator.Add
            else
                BinaryOperator.Less

        let operationSpan = span 3 8 15
        let left = Literal(StringValue "x", span 3 8 11)
        let right = Literal(IntegerValue 5L, span 3 14 15)
        let expression = Binary(operator, left, right, operationSpan)

        let query =
            { studentsCourse with
                Return = ValueProjection expression, span 3 1 15
            }

        expectDiagnostic DiagnosticCodes.MQ305 operationSpan query

    [<Fact>]
    let LiteralDivisionFailures_AreLeftToExecution () =
        let one = Literal(IntegerValue 1L, span 3 8 9)

        for value in [ IntegerValue 0L; NullValue ] do
            let divisor = Literal(value, span 3 14 18)
            let division = Binary(BinaryOperator.Divide, one, divisor, span 3 8 18)

            let query =
                { studentsCourse with
                    Return = ValueProjection division, span 3 1 18
                }

            let validated = validate query
            Assert.False validated.IsAggregate

    [<Fact>]
    let AggregateMixedWithTupleColumn_ReportsTheUnaggregatedReference () =
        let referenceSpan = span 3 16 18

        let name =
            Property(Variable(student, referenceSpan), PropertyName "Name", span 3 16 23)

        let count =
            FunctionCall(FunctionName "count", [ Variable(student, span 3 38 40) ], span 3 32 41)

        let output =
            ObjectProjection [ PropertyName "name", name; PropertyName "total", count ]

        let query =
            { studentsCourse with
                Return = output, span 3 1 43
            }

        expectDiagnostic DiagnosticCodes.MQ306 referenceSpan query

    [<Fact>]
    let ComposedAggregate_AllowsOtherAggregatesAndExternalParameters () =
        let parameter = VariableName "factor"

        let rating =
            Property(Variable(student, span 3 12 14), PropertyName "Rating", span 3 12 21)

        let sum = FunctionCall(FunctionName "sum", [ rating ], span 3 8 22)
        let count = FunctionCall(FunctionName "count", [ rating ], span 3 27 43)
        let average = Binary(BinaryOperator.Divide, sum, count, span 3 8 43)

        let scaled =
            Binary(BinaryOperator.Multiply, average, Variable(parameter, span 3 46 53), span 3 8 53)

        let output = ValueProjection scaled

        let query =
            { studentsCourse with
                Prolog = [ parameter, span 1 1 35 ]
                Return = output, span 3 1 53
            }

        match SemanticValidator.validateWithContext query (Set.singleton parameter) Limits.defaults with
        | Error diagnostics -> Assert.Fail(sprintf "Expected a validated aggregate, got %A" diagnostics)
        | Ok validated ->
            Assert.True validated.IsAggregate
            Assert.Equal<VariableKind>(VariableKind.ScalarVar, validated.VariableKinds[parameter])
            Assert.Equal<PlanOperator>(PlanOperator.Aggregate output, Planner.plan validated |> List.last)

    [<Fact>]
    let MissingExternalParameter_ReportsTheDeclaration () =
        let declaration = span 1 1 35

        let query =
            { studentsCourse with
                Prolog = [ VariableName "course", declaration ]
            }

        expectDiagnostic DiagnosticCodes.MQ307 declaration query

    [<Fact>]
    let ExtraExternalParameter_HasNoQuerySpan () =
        SemanticValidator.validateWithContext studentsCourse (Set.singleton (VariableName "unknown")) Limits.defaults
        |> assertDiagnostic DiagnosticCodes.MQ307 None

    [<Theory>]
    [<InlineData(false)>]
    [<InlineData(true)>]
    let NegativePagination_ReportsTheOffendingClauseSpan isOffset =
        let pageSpan = span 4 1 9

        let query =
            if isOffset then
                { studentsCourse with
                    Offset = Some(-1, pageSpan)
                }
            else
                { studentsCourse with
                    Limit = Some(-1, pageSpan)
                }

        expectDiagnostic DiagnosticCodes.MQ308 pageSpan query

    [<Fact>]
    let DuplicateKeysInNestedObject_ReportThatObject () =
        let duplicateKey = PropertyName "id"
        let objectSpan = span 3 18 34
        let first = Literal(IntegerValue 1L, span 3 24 25)
        let second = Literal(IntegerValue 2L, span 3 31 32)

        let nested =
            ObjectLiteral([ duplicateKey, first; duplicateKey, second ], objectSpan)

        let output = ObjectProjection [ PropertyName "nested", nested ]

        let query =
            { studentsCourse with
                Return = output, span 3 1 36
            }

        expectDiagnostic DiagnosticCodes.MQ309 objectSpan query

    [<Fact>]
    let ReturningAnElementDirectly_ReportsTheVariable () =
        let referenceSpan = span 3 8 10

        let query =
            { studentsCourse with
                Return = ValueProjection(Variable(student, referenceSpan)), span 3 1 10
            }

        expectDiagnostic DiagnosticCodes.MQ309 referenceSpan query

    [<Fact>]
    let SortWithAggregate_ReportsTheOrderItem () =
        let orderSpan = span 3 10 11

        let sort =
            {
                Expression = Literal(IntegerValue 1L, orderSpan)
                Descending = false
                Span = orderSpan
            }

        let count =
            FunctionCall(FunctionName "count", [ Variable(student, span 4 14 16) ], span 4 8 17)

        let query =
            { studentsCourse with
                OrderBy = [ sort ]
                Return = ValueProjection count, span 4 1 17
            }

        expectDiagnostic DiagnosticCodes.MQ309 orderSpan query

    [<Fact>]
    let AstDepthLimit_IsInclusiveAndReportsTheFirstDeeperNode () =
        let literalSpan = span 3 11 12
        let leaf = Literal(IntegerValue 2L, literalSpan)
        let inner = Unary(UnaryOperator.Negate, leaf, span 3 10 12)
        let outer = Unary(UnaryOperator.Negate, inner, span 3 8 13)

        let query =
            { studentsCourse with
                Where = None
                Return = ValueProjection outer, span 3 1 13
            }

        SemanticValidator.validateWithContext query Set.empty { Limits.defaults with MaxAstDepth = 2 }
        |> assertDiagnostic DiagnosticCodes.MQ203 (Some literalSpan)

        match SemanticValidator.validateWithContext query Set.empty { Limits.defaults with MaxAstDepth = 3 } with
        | Error diagnostics -> Assert.Fail(sprintf "Expected depth exactly at the limit to pass, got %A" diagnostics)
        | Ok _ -> ()
