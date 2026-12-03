module MetaQuery.Cli.Program

open System.Text.Json
open System.Threading
open MetaQuery.Application
open MetaQuery.Core
open MetaQuery.Storage.InMemory

let private printResponse response =
    let serializerOptions =
        JsonSerializerOptions(WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase)

    printfn "%s" (JsonSerializer.Serialize(response, serializerOptions))

[<EntryPoint>]
let main args =
    if args.Length = 0 || args[0] <> "run" then
        CommandLine.usage ()
        1
    else
        match CommandLine.parse (args |> Array.skip 1) with
        | Error message ->
            eprintfn "%s" message
            CommandLine.usage ()
            1
        | Ok options ->
            match CommandLine.loadQuery options with
            | Error message ->
                eprintfn "%s" message
                1
            | Ok query ->
                match options.Fixture with
                | None ->
                    eprintfn "--fixture is required."
                    1
                | Some fixturePath ->
                    match FixtureLoader.load fixturePath with
                    | Error message ->
                        eprintfn "%s" message
                        1
                    | Ok fixture ->
                        let repository = InMemoryGraphRepository(fixture) :> IGraphRepository
                        let engine = QueryService(repository) :> IMetaQueryEngine

                        let request =
                            {
                                Query = query
                                Parameters = options.Parameters
                            }

                        let response = engine.Execute(request, CancellationToken.None).Result
                        printResponse response
                        if response.Ok then 0 else 1
