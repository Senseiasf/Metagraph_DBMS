namespace MetaQuery.Storage.InMemory

open System
open System.IO
open System.Text.Json
open System.Xml
open MetaQuery.Core

type Fixture =
    {
        Snapshot: GraphSnapshot
        ElementOrder: ElementId list
    }

[<RequireQualifiedAccess>]
module FixtureLoader =
    let private stringValue (json: JsonElement) =
        match json.GetString() with
        | null -> raise (FormatException("Expected a JSON string."))
        | value -> value

    let private field name (json: JsonElement) = json.GetProperty(name: string)
    let private readString name json = field name json |> stringValue

    let private literal json =
        let value = field "value" json

        match readString "type" json with
        | "string" -> StringValue(stringValue value)
        | "integer" -> IntegerValue(value.GetInt64())
        | "decimal" -> DecimalValue(value.GetDecimal())
        | "boolean" -> BooleanValue(value.GetBoolean())
        | "dateTime" -> DateTimeValue(XmlConvert.ToDateTimeOffset(stringValue value))
        | "null" when value.ValueKind = JsonValueKind.Null -> NullValue
        | kind -> raise (FormatException($"Invalid fixture literal of type '{kind}'."))

    let private properties json =
        (field "properties" json).EnumerateObject()
        |> Seq.map (fun property -> PropertyName property.Name, literal property.Value)
        |> Map.ofSeq

    let private element (json: JsonElement) : Element =
        let parent =
            match json.TryGetProperty("parentId") with
            | true, value when value.ValueKind <> JsonValueKind.Null -> Some(ElementId(stringValue value))
            | _ -> None

        {
            Id = ElementId(readString "id" json)
            Type = ElementType(readString "type" json)
            ParentId = parent
            Properties = properties json
        }

    let private relation json : Relation =
        {
            Id = RelationId(readString "id" json)
            Type = RelationType(readString "type" json)
            From = ElementId(readString "from" json)
            To = ElementId(readString "to" json)
            Properties = properties json
        }

    let private read (json: JsonElement) =
        let elements =
            (field "elements" json).EnumerateArray() |> Seq.map element |> Seq.toList

        let relations =
            (field "relations" json).EnumerateArray() |> Seq.map relation |> Seq.toList

        let order = elements |> List.map _.Id
        let elementIds = order |> List.map (fun (ElementId id) -> id)

        let relationIds =
            relations
            |> List.map (fun relation ->
                let (RelationId id) = relation.Id
                id)

        let ids = elementIds @ relationIds

        if Set.count (Set.ofList ids) <> List.length ids then
            Error "Duplicate ID in graph fixture."
        else
            Ok
                {
                    Snapshot =
                        {
                            Elements = elements |> Seq.map (fun element -> element.Id, element) |> Map.ofSeq
                            Relations = relations
                        }
                    ElementOrder = order
                }

    let load path =
        try
            use stream = File.OpenRead path
            use json = JsonDocument.Parse(stream)
            read json.RootElement
        with
        | :? IOException
        | :? UnauthorizedAccessException
        | :? JsonException
        | :? ArgumentException
        | :? FormatException
        | :? InvalidOperationException
        | :? Collections.Generic.KeyNotFoundException as error -> Error error.Message
