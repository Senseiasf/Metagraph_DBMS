namespace MetaQuery.Core

type Direction =
    | Outgoing
    | Incoming
    | AnyDirection

type Element =
    {
        Id: ElementId
        Type: ElementType
        Properties: Map<PropertyName, PropertyValue>
        ParentId: ElementId option
    }

type Relation =
    {
        Id: RelationId
        Type: RelationType
        From: ElementId
        To: ElementId
        Properties: Map<PropertyName, PropertyValue>
    }

type GraphSnapshot =
    {
        Elements: Map<ElementId, Element>
        Relations: Relation list
    }
