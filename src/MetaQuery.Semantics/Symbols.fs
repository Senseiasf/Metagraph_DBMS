namespace MetaQuery.Semantics

open MetaQuery.Core

type internal SymbolTable = Map<VariableName, VariableKind>

[<RequireQualifiedAccess>]
module internal Symbols =
    let empty: SymbolTable = Map.empty

    let tryFind name (symbols: SymbolTable) = Map.tryFind name symbols

    let tryDeclare name kind (symbols: SymbolTable) =
        if Map.containsKey name symbols then
            None
        else
            Some(Map.add name kind symbols)
