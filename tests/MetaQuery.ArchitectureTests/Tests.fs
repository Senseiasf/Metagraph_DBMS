namespace MetaQuery_ArchitectureTests

open System
open System.IO
open System.Xml.Linq
open Xunit

type ArchitectureTests() =
    let projectName (path: string) =
        Path.GetFileNameWithoutExtension(path) |> Option.ofObj |> Option.defaultValue ""

    let projectReferences (path: string) =
        let document = XDocument.Load(path)

        document.Descendants(XName.Get("ProjectReference"))
        |> Seq.choose (fun node ->
            match node.Attribute(XName.Get("Include")) with
            | null -> None
            | value ->
                let directory =
                    Path.GetDirectoryName(path) |> Option.ofObj |> Option.defaultValue "."

                Some(Path.GetFullPath(Path.Combine(directory, value.Value))))
        |> Seq.toList

    let sourceProjects () =
        let root = Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "../../src"))

        Directory.GetFiles(root, "*.fsproj", SearchOption.AllDirectories)
        |> Array.toList

    let projectMap () =
        sourceProjects () |> List.map (fun path -> projectName path, path) |> Map.ofList

    [<Fact>]
    member _.SolutionContainsExpectedProjects() =
        let expected =
            [
                "MetaQuery.Core"
                "MetaQuery.Syntax"
                "MetaQuery.Semantics"
                "MetaQuery.Execution"
                "MetaQuery.Storage.InMemory"
                "MetaQuery.Storage.Metagraph"
                "MetaQuery.Application"
                "MetaQuery.Api"
                "MetaQuery.Cli"
            ]
            |> Set.ofList

        let actual = projectMap () |> Map.keys |> Set.ofSeq
        Assert.Equal<Set<string>>(expected, actual)

    [<Fact>]
    member _.ProjectGraphHasNoCycles() =
        let states = System.Collections.Generic.Dictionary<string, int>()

        let rec visit path =
            if states.ContainsKey(path) && states[path] = 1 then
                failwithf "Project reference cycle reaches %s" path
            elif states.ContainsKey(path) && states[path] = 2 then
                ()
            else
                states[path] <- 1
                projectReferences path |> List.iter visit
                states[path] <- 2

        sourceProjects () |> List.iter visit

    [<Fact>]
    member _.LayerBoundariesArePreserved() =
        let projects = projectMap ()

        let refs name =
            projects[name] |> projectReferences |> List.map projectName |> Set.ofList

        Assert.Empty(refs "MetaQuery.Core")

        let isolated =
            [
                "MetaQuery.Syntax"
                "MetaQuery.Semantics"
                "MetaQuery.Execution"
                "MetaQuery.Storage.InMemory"
                "MetaQuery.Storage.Metagraph"
            ]

        for name in isolated do
            let dependencies = refs name
            Assert.All(dependencies, fun dependency -> Assert.Equal("MetaQuery.Core", dependency))

        Assert.Equal<Set<string>>(Set [ "MetaQuery.Application"; "MetaQuery.Storage.InMemory" ], refs "MetaQuery.Api")
        Assert.Equal<Set<string>>(Set [ "MetaQuery.Application"; "MetaQuery.Storage.InMemory" ], refs "MetaQuery.Cli")

        Assert.Equal<Set<string>>(
            Set
                [
                    "MetaQuery.Core"
                    "MetaQuery.Syntax"
                    "MetaQuery.Semantics"
                    "MetaQuery.Execution"
                    "MetaQuery.Storage.InMemory"
                    "MetaQuery.Storage.Metagraph"
                ],
            refs "MetaQuery.Application"
        )

        Assert.DoesNotContain("MetaQuery.Api", refs "MetaQuery.Application")
        Assert.DoesNotContain("MetaQuery.Cli", refs "MetaQuery.Application")
