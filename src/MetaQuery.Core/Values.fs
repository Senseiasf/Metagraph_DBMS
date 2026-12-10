namespace MetaQuery.Core

open System

type PropertyValue =
    | StringValue of string
    | IntegerValue of int64
    | DecimalValue of decimal
    | BooleanValue of bool
    | DateTimeValue of DateTimeOffset
    | NullValue
