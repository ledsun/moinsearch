namespace Moinsearch.Search;

internal sealed record PageSnapshot(
    int Version,
    DateTimeOffset LastModifiedUtc,
    string? PageText);
