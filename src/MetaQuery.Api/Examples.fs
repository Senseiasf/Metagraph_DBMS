namespace MetaQuery.Api

open System
open System.Collections.Generic
open System.Globalization
open System.IO
open System.Text.Json

type ExampleDto =
    {
        Id: string
        Title: string
        Query: string
        Parameters: Dictionary<string, JsonElement>
    }

[<RequireQualifiedAccess>]
module Examples =
    let private formatTitle (id: string) =
        id.Split([| '-'; '_' |], StringSplitOptions.RemoveEmptyEntries)
        |> Array.map (fun part -> CultureInfo.InvariantCulture.TextInfo.ToTitleCase(part))
        |> fun parts -> String.Join(" ", parts)

    let private loadParameters (directoryPath: string) (id: string) =
        let paramsPath = Path.Combine(directoryPath, $"{id}.params.json")
        let result = Dictionary<string, JsonElement>()

        if File.Exists(paramsPath) then
            let element = JsonElement.Parse(File.ReadAllText(paramsPath))

            if element.ValueKind = JsonValueKind.Object then
                for property in element.EnumerateObject() do
                    result[property.Name] <- property.Value.Clone()

        result

    let load (directoryPath: string) : ExampleDto array =
        if not (Directory.Exists(directoryPath)) then
            [||]
        else
            Directory.GetFiles(directoryPath, "*.mq", SearchOption.TopDirectoryOnly)
            |> Array.sort
            |> Array.map (fun path ->
                let id =
                    Path.GetFileNameWithoutExtension(path) |> Option.ofObj |> Option.defaultValue ""

                {
                    Id = id
                    Title = formatTitle id
                    Query = File.ReadAllText(path)
                    Parameters = loadParameters directoryPath id
                })
