namespace Sollicito.Infrastructure.Persistance;

/// <summary>
/// La base n'existe plus, alors que ses copies sont là (ADR-0025) : la fenêtre propose alors d'en restaurer une, ou d'ouvrir
/// une base vide. Jamais levée pour une première installation, qui n'a aucune copie. Sans chemin.
/// </summary>
public sealed class BaseDisparue : InvalidOperationException
{
    /// <summary>La base disparue, sans le chemin de son fichier.</summary>
    public BaseDisparue()
        : base("La base de données a disparu, et des copies d'elle sont gardées.")
    {
    }
}
