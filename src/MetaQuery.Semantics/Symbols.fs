namespace MetaQuery.Semantics

open MetaQuery.Core

type internal SymbolTable = Map<VariableName, VariableKind>

[<RequireQualifiedAccess>]
module internal Symbols =
    let empty: SymbolTable = Map.empty

    let contains name (symbols: SymbolTable) = Map.containsKey name symbols

    let tryDeclare name kind (symbols: SymbolTable) =
        if contains name symbols then
            None
        else
            Some(Map.add name kind symbols)
