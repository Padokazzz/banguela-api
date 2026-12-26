namespace Banguela.Api.Contracts;

/// <summary>Public health metadata that does not expose internal service state.</summary>
public sealed record HealthResponse(string Status, string Service, string Version);
