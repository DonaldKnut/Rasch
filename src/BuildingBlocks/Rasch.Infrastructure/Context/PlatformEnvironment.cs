using System.ComponentModel.DataAnnotations;

namespace Rasch.Infrastructure.Context;

/// <summary>
/// Sandbox and production are separate deployments with separate databases (ADR-012). This setting tells a deployment
/// which one it is; credentials issued by one are rejected by the other.
/// </summary>
public enum PlatformEnvironment
{
    Sandbox = 1,
    Production = 2,
}

public sealed class PlatformOptions
{
    public const string SectionName = "Platform";

    [Required]
    [EnumDataType(typeof(PlatformEnvironment))]
    public PlatformEnvironment Environment { get; set; } = PlatformEnvironment.Sandbox;

    /// <summary>Base URL of the merchant dashboard, used to build links in emails.</summary>
    [Required]
    [Url]
    public string DashboardBaseUrl { get; set; } = "http://localhost:3001";
}
