using System.Globalization;
using Sollicito.Application.Relances;
using Sollicito.Application.Sauvegardes;

namespace Sollicito.Fenetre;

/// <summary>La question que pose le dialogue de la restauration : son titre, et ce que l'utilisateur doit savoir.</summary>
/// <param name="Titre">La question, avec la date de la copie.</param>
/// <param name="Texte">Ce qui sera perdu, et ce que Sollicito garde d'abord.</param>
internal sealed record QuestionDeRestauration(string Titre, string Texte);

/// <summary>
/// Ce qui demande à l'utilisateur s'il restaure une copie (#28, ADR-0012) : un dialogue de Windows dans la version
/// publiée, qu'un script de la page ne peut pas cliquer. Rien n'est remplacé sans son oui.
/// </summary>
internal interface IConfirmationDeLaRestauration
{
    /// <summary>
    /// Vrai si l'utilisateur a choisi « Restaurer » ; faux s'il a annulé ou fermé le dialogue. Au lancement, la fenêtre
    /// n'existe pas encore : le dialogue n'a pas de propriétaire (#96).
    /// </summary>
    bool Confirmer(IWin32Window? proprietaire, QuestionDeRestauration question);

    /// <summary>
    /// La réponse à la question d'une base disparue, au lancement, sans fenêtre propriétaire (ADR-0025). Fermer le dialogue ne
    /// vaut aucun des deux boutons.
    /// </summary>
    ReponseSansBase DemanderSansBase(QuestionDeRestauration question);
}

/// <summary>Ce que l'utilisateur répond quand sa base a disparu (ADR-0025).</summary>
internal enum ReponseSansBase
{
    /// <summary>Le dialogue fermé : Sollicito se ferme, sans rien créer.</summary>
    Fermer,

    /// <summary>« Restaurer » : la base se refait à partir de la copie.</summary>
    Restaurer,

    /// <summary>« Ouvrir une base vide » : les copies restent.</summary>
    OuvrirUneBaseVide,
}

/// <summary>Les textes du dialogue de la restauration, mot pour mot (#28 ; au lancement, #96).</summary>
internal static class TextesDeLaRestauration
{
    /// <summary>Le bouton qui restaure.</summary>
    public const string BoutonRestaurer = "Restaurer";

    /// <summary>Le bouton qui renonce, choisi par défaut.</summary>
    public const string BoutonAnnuler = "Annuler";

    /// <summary>Le bouton qui ouvre une base vide, quand la base a disparu (ADR-0025).</summary>
    public const string BoutonBaseVide = "Ouvrir une base vide";

    private const string PerteDUneBaseSaine =
        "Votre base sera remplacée par cette copie : tout ce que vous avez saisi ou modifié depuis sera perdu. Sollicito "
        + "garde d'abord une copie de votre base actuelle : vous pourrez y revenir depuis les réglages.";

    // Une base abîmée ne se copie plus par VACUUM INTO : ses fichiers se gardent tels quels, et ne se restaurent pas. Le
    // dialogue ne promet donc aucun retour.
    private const string PerteDUneBaseAbimee =
        "Votre base actuelle est abîmée : elle sera remplacée par cette copie, et tout ce que vous avez saisi ou modifié "
        + "depuis sera perdu. Sollicito garde d'abord ses fichiers tels quels, dans le dossier des sauvegardes par défaut, "
        + "mais ne pourra pas les restaurer.";

    private const string AutreInstallation =
        "Cette copie vient d'une autre installation de Sollicito : un autre poste, ou celui-ci avant une réinstallation.";

    /// <summary>La question pour cette demande : la date de la copie, à l'heure de ce poste, et ce qui sera perdu.</summary>
    public static QuestionDeRestauration Question(DemandeDeRestauration demande, TimeZoneInfo fuseau)
    {
        ArgumentNullException.ThrowIfNull(demande);

        var texte = demande.EtatDeLaBase == EtatDeLaBase.Saine ? PerteDUneBaseSaine : PerteDUneBaseAbimee;
        if (demande.Sorte == SorteDeCopie.DuJourDUneAutreInstallation)
        {
            texte += "\n\n" + AutreInstallation;
        }

        return new QuestionDeRestauration($"Restaurer la copie du {DateEtHeure(demande.FaiteLe, fuseau)} ?", texte);
    }

    private const string PerteAuLancement =
        "Votre base est abîmée. Sollicito peut la remplacer par cette copie, la plus récente qui soit utilisable : tout ce "
        + "que vous avez saisi ou modifié depuis sera perdu.\n\n"
        + "Sollicito garde d'abord les fichiers abîmés tels quels, mais ne pourra pas les restaurer. Si vous annulez, il se "
        + "ferme sans rien changer.";

    private const string CopiePlusRecenteNonLue =
        "Une copie plus récente n'a pas pu être lue. Pour réessayer, annulez, puis relancez Sollicito.";

    private const string DossierIllisibleAuLancement =
        MessagesDuLancement.DossierChoisiNonLu + " Pour l'utiliser, annulez, rebranchez son support, puis relancez Sollicito.";

    /// <summary>
    /// La question du lancement, quand la base ne s'ouvre plus (#96) ; elle dit aussi si une copie plus récente, ou le
    /// dossier choisi pour les copies, n'a pas pu se lire.
    /// </summary>
    public static QuestionDeRestauration QuestionDuLancement(DemandeDeRestauration demande, TimeZoneInfo fuseau, bool copiePlusRecenteNonLue, bool dossierChoisiIllisible)
    {
        ArgumentNullException.ThrowIfNull(demande);

        return new QuestionDeRestauration(
            $"Votre base ne s'ouvre plus. Restaurer la copie du {DateEtHeure(demande.FaiteLe, fuseau)} ?",
            AvecCeQuiNeSEstPasLu(PerteAuLancement, copiePlusRecenteNonLue, dossierChoisiIllisible));
    }

    private const string PerteSansBase =
        "Le fichier de votre base n'est plus là. Sollicito peut la refaire à partir de cette copie, la plus récente qui soit "
        + "utilisable : ce que vous avez saisi ou modifié depuis est perdu. Sinon, il s'ouvre avec une base vide, et vos copies "
        + "restent.";

    /// <summary>La question du lancement, quand la base a disparu (ADR-0025), avec les mêmes ajouts.</summary>
    public static QuestionDeRestauration QuestionSansBase(DemandeDeRestauration demande, TimeZoneInfo fuseau, bool copiePlusRecenteNonLue, bool dossierChoisiIllisible)
    {
        ArgumentNullException.ThrowIfNull(demande);

        return new QuestionDeRestauration(
            $"Votre base a disparu. Restaurer la copie du {DateEtHeure(demande.FaiteLe, fuseau)} ?",
            AvecCeQuiNeSEstPasLu(PerteSansBase, copiePlusRecenteNonLue, dossierChoisiIllisible));
    }

    private static string AvecCeQuiNeSEstPasLu(string texte, bool copiePlusRecenteNonLue, bool dossierChoisiIllisible)
    {
        if (copiePlusRecenteNonLue)
        {
            texte += "\n\n" + CopiePlusRecenteNonLue;
        }

        if (dossierChoisiIllisible)
        {
            texte += "\n\n" + DossierIllisibleAuLancement;
        }

        return texte;
    }

    /// <summary>Un instant, à l'heure de ce fuseau, en français, sans dépendre de la langue de Windows : « 18 novembre 2026 à 21:04 ».</summary>
    public static string DateEtHeure(DateTime instantUtc, TimeZoneInfo fuseau)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(instantUtc, DateTimeKind.Utc), fuseau);
        return $"{BrouillonDeRelance.EnToutesLettres(DateOnly.FromDateTime(local))} à {local.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }
}

/// <summary>
/// Le dialogue de Windows de la version publiée : « Restaurer » ou « Annuler », ce dernier par défaut ; quand la base a
/// disparu, « Restaurer », par défaut, ou « Ouvrir une base vide ».
/// </summary>
internal sealed class ConfirmationParLeDialogue : IConfirmationDeLaRestauration
{
    public bool Confirmer(IWin32Window? proprietaire, QuestionDeRestauration question)
    {
        ArgumentNullException.ThrowIfNull(question);

        var restaurer = new TaskDialogButton(TextesDeLaRestauration.BoutonRestaurer);
        var annuler = new TaskDialogButton(TextesDeLaRestauration.BoutonAnnuler);
        var page = new TaskDialogPage
        {
            Caption = "Sollicito",
            Heading = question.Titre,
            Text = question.Texte,
            Icon = TaskDialogIcon.Warning,
            Buttons = { restaurer, annuler },
            DefaultButton = annuler,
            AllowCancel = true,
        };
        return (proprietaire is null ? TaskDialog.ShowDialog(page) : TaskDialog.ShowDialog(proprietaire, page)) == restaurer;
    }

    public ReponseSansBase DemanderSansBase(QuestionDeRestauration question)
    {
        ArgumentNullException.ThrowIfNull(question);

        var restaurer = new TaskDialogButton(TextesDeLaRestauration.BoutonRestaurer);
        var baseVide = new TaskDialogButton(TextesDeLaRestauration.BoutonBaseVide);
        // Fermé par la croix ou par Échap, il rend le bouton « Annuler » de Windows, qu'il ne montre pas.
        var reponse = TaskDialog.ShowDialog(new TaskDialogPage
        {
            Caption = "Sollicito",
            Heading = question.Titre,
            Text = question.Texte,
            Icon = TaskDialogIcon.Warning,
            Buttons = { restaurer, baseVide },
            DefaultButton = restaurer,
            AllowCancel = true,
        });
        return reponse == restaurer ? ReponseSansBase.Restaurer
            : reponse == baseVide ? ReponseSansBase.OuvrirUneBaseVide
            : ReponseSansBase.Fermer;
    }
}
