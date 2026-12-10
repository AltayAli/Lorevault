namespace Lorevault.Tests.Support;

/// <summary>
/// Integration tests share one API host + Postgres container. Scoped to this collection (not the
/// assembly) so unit tests run without Docker. Tests inside the collection run sequentially.
/// </summary>
[CollectionDefinition(Name)]
public sealed class ApiTestGroup : ICollectionFixture<LorevaultApiFactory>
{
    public const string Name = "api";
}
