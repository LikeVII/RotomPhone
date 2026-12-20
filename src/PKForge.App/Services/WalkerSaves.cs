using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>Writes the open save after a walker transfer, with the app's usual safety (a restore point is made first).</summary>
internal static class WalkerSaves
{
    /// <summary>Null when the save was written (or nothing changed), else the reason in French.</summary>
    public static async Task<string?> SaveAsync(IServiceProvider services)
    {
        var sessions = services.GetService<ISaveSessionService>();
        var session = sessions?.Current;
        var engine = sessions?.CurrentSession;
        var writer = services.GetService<ISafeSaveWriter>();
        if (sessions is null || session is null || engine is null || writer is null) return "Aucune save ouverte à enregistrer.";
        try
        {
            var candidate = engine.Serialize();
            var receipt = await writer.WriteAsync(session.Document.DocumentId, session.Snapshot, candidate, "Pokéwalker");
            if (receipt.Changed)
            {
                sessions.MarkWritten(session.Document.DocumentId, candidate);
                var id = session.Document.DocumentId;
                if (LibrarySaveAccess.IsLibrary(id)
                    && Guid.TryParseExact(Path.GetFileNameWithoutExtension(id[LibrarySaveAccess.Prefix.Length..]), "N", out var guid))
                    services.GetService<SaveLibrary>()?.Refresh(guid);
            }
            return null;
        }
        catch (Exception e)
        {
            AppLog.Warn("pokewalker", $"Enregistrement: {e.Message}");
            return "La save n'a pas pu être enregistrée : " + e.Message;
        }
    }
}
