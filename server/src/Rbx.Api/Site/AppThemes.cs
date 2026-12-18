using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
namespace Rbx.Api.Site;

             
                                                                                                         
                                                                                                                                  
              
public static class AppThemes
{
    public static readonly string[] Names =
    {
        "Default", "Amethyst", "Emerald", "Peridot", "Rose", "Ruby", "CosmicDust", "PolarFreeze", "SuperCharge", "ElectricLime", "LavaGlow",
        "StarBurst", "PixelPop", "NebulaDrift", "NitroFrost", "CircuitRush", "KineticEnergy", "InfernoBlast", "HyperPlum", "QuantumPulse",
        "Classic", "Halloween2026",
    };

    public static bool IsKnown(string? name) => name is not null && Names.Contains(name);

                                                                                                
    public static string Key(string name) => Regex.Replace(name, "([a-z])([A-Z0-9])", "$1-$2").ToLowerInvariant();

    public static Task<bool> IsMember(AppDb db, long userId) =>
        db.PremiumMemberships.AnyAsync(p => p.UserId == userId && p.ExpiresAt > DateTime.UtcNow);
}
