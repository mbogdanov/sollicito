namespace Sollicito.Api.Donnees;

/// <summary>
/// Dit si le lancement s'arrête sur une base disparue (<see cref="Infrastructure.Persistance.BaseDisparue"/>, ADR-0025), au lieu
/// d'en créer une vide.
/// Seule la fenêtre hôte, qui sait poser la question, l'active, avant de démarrer l'API ; elle le laisse éteint pour le
/// démarrage qui ouvre une base vide.
/// </summary>
public sealed class SignalDUneBaseDisparue
{
    /// <summary>Vrai si une base disparue arrête le lancement.</summary>
    public bool Actif { get; set; }
}
