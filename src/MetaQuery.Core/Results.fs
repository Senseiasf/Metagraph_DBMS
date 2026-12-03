namespace MetaQuery.Core

type QueryValue =
    | Scalar of PropertyValue
    | Object of (PropertyName * QueryValue) list

type ColumnName = ColumnName of string
type Row = QueryValue list

type QueryResult =
    {
        Columns: ColumnName list
        Rows: Row list
    }
