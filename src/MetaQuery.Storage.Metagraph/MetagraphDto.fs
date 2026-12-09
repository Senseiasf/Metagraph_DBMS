namespace MetaQuery.Storage.Metagraph

open System
open System.Collections.Generic
open System.Globalization
open System.Text.Json
open System.Text.Json.Serialization

/// GEP IDs have a textual representation even when the provider sends a JSON uint64.
type GepId =
    private
    | GepId of string

    member this.Value =
        let (GepId value) = this
        value

    static member TryCreate(value: string | null) =
        match value with
        | null -> None
        | text when String.IsNullOrWhiteSpace(text) || text = "." || text = ".." -> None
        | text -> Some(GepId text)

type internal GepIdConverter() =
    inherit JsonConverter<GepId>()

    override _.HandleNull = true

    override _.Read(reader: byref<Utf8JsonReader>, _, _) =
        let value =
            match reader.TokenType with
            | JsonTokenType.String -> reader.GetString()
            | JsonTokenType.Number ->
                match reader.TryGetUInt64() with
                | true, id -> id.ToString(CultureInfo.InvariantCulture)
                | false, _ -> raise (JsonException("Expected a uint64 GEP identifier."))
            | _ -> raise (JsonException("Expected a string or uint64 GEP identifier."))

        match GepId.TryCreate(value) with
        | Some id -> id
        | None -> raise (JsonException("Invalid GEP identifier."))

    override _.Write(writer, value, _) = writer.WriteStringValue(value.Value)

[<CLIMutable>]
type HealthResponse =
    {
        [<JsonRequired>]
        Status: string
        [<JsonRequired>]
        HeadRevision: uint64
        [<JsonRequired>]
        Engine: string
    }

[<CLIMutable>]
type TypedLiteralDto =
    {
        [<JsonRequired>]
        DataType: string
        [<JsonRequired>]
        Value: JsonElement
    }

[<CLIMutable>]
type LinkDto =
    {
        [<JsonRequired>]
        Kind: string
        [<JsonRequired>]
        FromId: GepId
        [<JsonRequired>]
        ToId: GepId
        SourcePort: string | null
        TargetPort: string | null
        [<JsonRequired>]
        Active: bool
        [<JsonRequired>]
        Revision: uint64
    }

[<CLIMutable>]
type MetagraphElementDto =
    {
        [<JsonRequired>]
        Id: GepId
        [<JsonRequired>]
        Kind: string
        [<JsonRequired>]
        Type: string
        [<JsonRequired>]
        Revision: uint64
        [<JsonRequired>]
        Attributes: Dictionary<string, TypedLiteralDto>
        Children: GepId array | null
        Links: LinkDto array | null
    }

[<CLIMutable>]
type SubgraphDto =
    {
        [<JsonRequired>]
        RootId: GepId
        [<JsonRequired>]
        Revision: uint64
        [<JsonRequired>]
        Elements: MetagraphElementDto array
        [<JsonRequired>]
        Links: LinkDto array
    }

type FilterClauseDto =
    {
        Field: string
        Operator: string
        Value: TypedLiteralDto
    }

type TraversalStepDto =
    {
        Direction: string
        LinkKind: string
        TargetType: string | null
        MaxDepth: Nullable<int>
    }

type SortClauseDto =
    {
        Field: string
        Descending: Nullable<bool>
    }

type AggregateClauseDto =
    {
        Function: string
        Field: string | null
        Alias: string
    }

type StructuredQueryRequest =
    {
        ElementType: string | null
        Filters: FilterClauseDto array | null
        Traversals: TraversalStepDto array | null
        SelectFields: string array | null
        GroupByFields: string array | null
        Aggregates: AggregateClauseDto array | null
        OrderBy: SortClauseDto array | null
        Skip: Nullable<int>
        Take: Nullable<int>
        Revision: Nullable<uint64>
    }

    static member Empty: StructuredQueryRequest =
        {
            ElementType = null
            Filters = null
            Traversals = null
            SelectFields = null
            GroupByFields = null
            Aggregates = null
            OrderBy = null
            Skip = Nullable()
            Take = Nullable()
            Revision = Nullable()
        }

[<CLIMutable>]
type StructuredQueryResponse =
    {
        [<JsonRequired>]
        Revision: uint64
        [<JsonRequired>]
        TotalCount: int
        Elements: MetagraphElementDto array | null
        Rows: Dictionary<string, JsonElement> array | null
        ColumnTypes: Dictionary<string, string> | null
    }

module internal MetagraphJson =
    let options =
        let configured =
            JsonSerializerOptions(
                JsonSerializerDefaults.Web,
                NumberHandling = JsonNumberHandling.Strict,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                RespectNullableAnnotations = true
            )

        configured.Converters.Add(GepIdConverter())
        configured.MakeReadOnly(true)
        configured

    // System.Text.Json checks property nullability but does not check collection items.
    let private present value =
        not (LanguagePrimitives.PhysicalEquality value Unchecked.defaultof<_>)

    let private optionalItems validate (items: 'T array | null) =
        match items with
        | null -> true
        | values -> Array.forall validate values

    let validElement (element: MetagraphElementDto) =
        present element
        && Seq.forall present element.Attributes.Values
        && optionalItems present element.Links

    let validSubgraph (subgraph: SubgraphDto) =
        Array.forall validElement subgraph.Elements
        && Array.forall present subgraph.Links

    let validQuery (result: StructuredQueryResponse) =
        result.TotalCount >= 0
        && optionalItems validElement result.Elements
        && optionalItems present result.Rows
