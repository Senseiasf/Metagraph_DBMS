module internal MetaQuery.Cli.CommandLine

open System
open System.Collections.Generic
open System.IO
open System.Text.Json

type Options =
    {
        Query: string option
        QueryFile: string option
        Fixture: string option
        Parameters: Dictionary<string, JsonElement>
    }

let usage () =
    eprintfn "Usage: mq run (--file <path> | --query <text>) --fixture <path> [--param name=value]"

let private parseParameter (text: string) =
    let separator = text.IndexOf('=')

    if separator <= 0 then
        Error "Parameter must have the form name=value."
    else
        let name = text.Substring(0, separator)
        let rawValue = text.Substring(separator + 1)

        try
            Ok(name, JsonElement.Parse(rawValue))
        with :? JsonException ->
            Ok(name, JsonSerializer.SerializeToElement(rawValue))

let parse (args: string array) =
    let options =
        {
            Query = None
            QueryFile = None
            Fixture = None
            Parameters = Dictionary<string, JsonElement>()
        }

    let rec loop index current =
        if index = args.Length then
            match current.Query, current.QueryFile, current.Fixture with
            | Some _, Some _, _ -> Error "Use either --query or --file, not both."
            | None, None, _ -> Error "One of --query or --file is required."
            | _, _, None -> Error "--fixture is required."
            | _, _, Some path when String.IsNullOrEmpty(path) -> Error "--fixture requires a non-empty path."
            | _ -> Ok current
        elif
            args[index] = "--file"
            || args[index] = "--query"
            || args[index] = "--fixture"
            || args[index] = "--param"
        then
            if index + 1 >= args.Length then
                Error $"Missing value for {args[index]}."
            else
                let option = args[index]
                let value = args[index + 1]

                match option with
                | "--file" -> loop (index + 2) { current with QueryFile = Some value }
                | "--query" -> loop (index + 2) { current with Query = Some value }
                | "--fixture" -> loop (index + 2) { current with Fixture = Some value }
                | _ ->
                    match parseParameter value with
                    | Error message -> Error message
                    | Ok(name, parameter) ->
                        current.Parameters[name] <- parameter
                        loop (index + 2) current
        else
            Error $"Unknown argument: {args[index]}"

    loop 0 options

let loadQuery options =
    match options.Query, options.QueryFile with
    | Some query, None -> Ok query
    | None, Some path ->
        try
            Ok(File.ReadAllText path)
        with error ->
            Error error.Message
    | _ -> Error "Exactly one query source is required."
