namespace MetaQuery.Syntax

open MetaQuery.Core

[<RequireQualifiedAccess>]
type TokenKind =
    // Keywords (section 4.3, lowercase)
    | For
    | Let
    | In
    | Where
    | Order
    | By
    | Return
    | Elements
    | Neighbors
    | Children
    | Descendants
    | Out
    | Any
    | Declare
    | Variable
    | External
    | Ascending
    | Descending
    | True
    | False
    | Null
    | Div
    | Mod
    | And
    | Or
    | Not
    | Limit
    | Offset
    // Identifiers and literals
    | VariableRef of string
    | Identifier of string
    | StringLiteral of string
    | IntLiteral of int64
    | DecimalLiteral of decimal
    | OutOfRangeNumber of string
    // Operators
    | Assign
    | Equal
    | NotEqual
    | Less
    | LessOrEqual
    | Greater
    | GreaterOrEqual
    | Plus
    | Minus
    | Star
    // Delimiters
    | LParen
    | RParen
    | LBrace
    | RBrace
    | Comma
    | Semicolon
    | Colon
    | Dot
    | UnsupportedSymbol of char
    | Eof

type Token = { Kind: TokenKind; Span: SourceSpan }
