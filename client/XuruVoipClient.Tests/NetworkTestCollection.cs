using Xunit;

namespace XuruVoipClient.Tests;

/// <summary>
/// Tests that run a real loopback HTTP server. They are kept out of parallel execution: when other test
/// classes saturate the thread pool, the server can start reading a request after its 5 second deadline
/// and close the connection, which made these tests fail on busy machines.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class NetworkTestCollection
{
    public const string Name = "Loopback network";
}
