namespace MetaQuery.Application

open System
open MetaQuery.Core
open MetaQuery.Storage.Metagraph
open Microsoft.Extensions.DependencyInjection

/// Composition of the graph storage providers that sit behind `IGraphRepository`.
[<RequireQualifiedAccess>]
module GraphProviders =
    /// Registers the Metagraph read client: a named HTTP client with retries for transient
    /// failures. Address and request timeout come from `settings` when the first client is
    /// created.
    let addMetagraphClient (services: IServiceCollection) (settings: IServiceProvider -> Uri * TimeSpan) =
        MetagraphClient.addHttpClientWith services settings |> ignore

    /// Adapts the registered Metagraph client to the graph port. `revision` pins reads to one
    /// storage revision; `None` reads the current one.
    let metagraphRepository (services: IServiceProvider) (revision: uint64 option) : IGraphRepository =
        let client = services.GetRequiredService<IMetagraphClient>()
        MetagraphRepository(client, ?revision = revision) :> IGraphRepository
