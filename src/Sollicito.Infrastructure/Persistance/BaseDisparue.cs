namespace Sollicito.Infrastructure.Persistance;

/// <summary>
/// La base n'existe plus, alors que des copies d'elle sont là, ou que le dossier choisi pour elles ne se lit pas (ADR-0025) :
/// la fenêtre propose alors d'en restaurer une, si l'une se vérifie, ou d'ouvrir une base vide. Jamais levée pour une première
/// installation, qui n'a ni copie ni dossier choisi. Sans chemin.
/// </summary>
public sealed class BaseDisparue : InvalidOperationException
{
    /// <summary>La base disparue, sans le chemin de son fichier.</summary>
    public BaseDisparue()
        : base("La base de données a disparu.")
    {
    }
}
