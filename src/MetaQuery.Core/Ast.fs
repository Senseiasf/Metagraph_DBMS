namespace MetaQuery.Core

type VariableName = VariableName of string
type FunctionName = FunctionName of string

[<RequireQualifiedAccess>]
type BinaryOperator =
    | Equal
    | NotEqual
    | Less
    | LessOrEqual
    | Greater
    | GreaterOrEqual
    | Add
    | Subtract
    | Multiply
    | Divide
    | Modulo
    | And
    | Or

[<RequireQualifiedAccess>]
type UnaryOperator =
    | Not
    | Negate

type Expression =
    | Literal of PropertyValue * SourceSpan
    | Variable of VariableName * SourceSpan
    | Property of Expression * PropertyName * SourceSpan
    | FunctionCall of FunctionName * Expression list * SourceSpan
    | Binary of BinaryOperator * Expression * Expression * SourceSpan
    | Unary of UnaryOperator * Expression * SourceSpan
    | ObjectLiteral of (PropertyName * Expression) list * SourceSpan

[<RequireQualifiedAccess>]
module Expression =
    let span =
        function
        | Literal(_, span)
        | Variable(_, span)
        | Property(_, _, span)
        | FunctionCall(_, _, span)
        | Binary(_, _, _, span)
        | Unary(_, _, span)
        | ObjectLiteral(_, span) -> span

[<RequireQualifiedAccess>]
type Axis =
    | Children
    | Descendants
    | Outgoing
    | Incoming
    | AnyDirection

type Source =
    | RootElements of ElementType * SourceSpan
    | Step of origin: VariableName * axis: Axis * name: string option * span: SourceSpan

type Clause =
    | ForClause of variable: VariableName * source: Source * span: SourceSpan
    | LetClause of variable: VariableName * expr: Expression * span: SourceSpan

type OrderItem =
    {
        Expression: Expression
        Descending: bool
        Span: SourceSpan
    }

type Projection =
    | ObjectProjection of (PropertyName * Expression) list
    | ValueProjection of Expression

type QueryAst =
    {
        Prolog: (VariableName * SourceSpan) list
        Clauses: Clause list
        Where: Expression option
        OrderBy: OrderItem list
        Return: Projection * SourceSpan
        Limit: (int * SourceSpan) option
        Offset: (int * SourceSpan) option
        Span: SourceSpan
    }
