using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Sollicito.Api.Donnees;
using Sollicito.Api.Sauvegardes;
using Sollicito.Application.Sauvegardes;

namespace Sollicito.Fenetre;

/// <summary>
/// Le démarrage de l'API, avant la fenêtre. Quand la base est abîmée et ne s'ouvre plus (#96, ADR-0024), Sollicito cherche
/// la copie la plus récente qui se vérifie, et demande à l'utilisateur s'il la restaure : sur son oui, la base se remplace,
/// et l'API redémarre une seule fois ; sinon, rien ne change. Quand la base a disparu (ADR-0025), il demande de même
/// s'il restaure la copie, s'il y en a une, ou s'il ouvre une base vide.
/// </summary>
internal static class DemarrageDeLApi
{
    /// <summary>
    /// Démarre l'API que <paramref name="construire"/> construit, et la rend ; <c>null</c> si le lancement s'arrête sur une
    /// base abîmée ou disparue, une fois l'utilisateur prévenu par <paramref name="signaler"/>, sauf s'il a lui-même annulé.
    /// Toute autre erreur se lève telle quelle, hors celle du démarrage qui suit une restauration.
    /// </summary>
    public static WebApplication? Demarrer(Func<WebApplication> construire, IConfirmationDeLaRestauration confirmation, Action<string> signaler)
    {
        var api = construire();
        api.Services.GetRequiredService<SignalDUneBaseDisparue>().Actif = true;
        EtatDeLaBase etat;
        try
        {
            Attendre(() => api.StartAsync());
            return api;
        }
        catch (Exception erreur) when (MessagesDuLancement.EstUneBaseAbimee(erreur) || MessagesDuLancement.EstUneBaseDisparue(erreur))
        {
            // L'API n'a pas démarré, mais ses services répondent, et elle tient encore le verrou du dossier.
            etat = MessagesDuLancement.EstUneBaseAbimee(erreur) ? EtatDeLaBase.Abimee : EtatDeLaBase.Absente;
        }

        Suite suite;
        string? message;
        try
        {
            (suite, message) = Proposer(api.Services.GetRequiredService<RestaurationDeLaBase>(), confirmation, etat);
        }
        finally
        {
            // Libérée avant le second démarrage, à qui son verrou du dossier dirait « déjà ouvert », et avant tout message,
            // qui demande de relancer Sollicito. Sans l'arrêter : elle n'a pas démarré, et rien ne doit copier la base.
            Attendre(() => api.DisposeAsync().AsTask());
        }

        if (suite == Suite.OuvrirLaBaseRestauree)
        {
            return Redemarrer(construire, signaler);
        }

        if (suite == Suite.OuvrirUneBaseVide)
        {
            // Sans le signal : l'API crée la base, comme à une première installation.
            var neuve = construire();
            Attendre(() => neuve.StartAsync());
            return neuve;
        }

        if (message is not null)
        {
            signaler(message);
        }

        return null;
    }

    private enum Suite
    {
        Arreter,
        OuvrirLaBaseRestauree,
        OuvrirUneBaseVide,
    }

    // Une seule fois : un second échec se dit, sans jamais reposer la question.
    private static WebApplication? Redemarrer(Func<WebApplication> construire, Action<string> signaler)
    {
        var api = construire();
        // La base restaurée qui disparaît de nouveau ne se refait pas vide : l'échec se dit, et la question revient (ADR-0025).
        api.Services.GetRequiredService<SignalDUneBaseDisparue>().Actif = true;
        try
        {
            Attendre(() => api.StartAsync());
            return api;
        }
        catch (Exception erreur) when (erreur is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Attendre(() => api.DisposeAsync().AsTask());
            signaler(MessagesDuLancement.RestaureeSansOuverture);
            return null;
        }
    }

    // Ce que fait la suite du lancement ; s'il s'arrête, ce qu'il faut dire à l'utilisateur, ou rien s'il a annulé.
    private static (Suite Suite, string? Message) Proposer(RestaurationDeLaBase restauration, IConfirmationDeLaRestauration confirmation, EtatDeLaBase etat)
    {
        var recherche = Attendre(() => restauration.ChercherUneCopieAsync(etat, CancellationToken.None));
        var demande = recherche.Demande;
        if (etat == EtatDeLaBase.Absente)
        {
            // Sans copie à restaurer, la question se pose quand même : ni silence, ni blocage. Il n'y a plus de base à sauver, et
            // s'arrêter là, comme devant une base abîmée, interdirait Sollicito pour toujours à qui a perdu ses copies.
            var question = demande is null
                ? TextesDeLaRestauration.QuestionSansCopie(recherche.CopiesNonLues, recherche.DossierChoisiIllisible)
                : TextesDeLaRestauration.QuestionSansBase(demande, TimeZoneInfo.Local, recherche.CopiesNonLues, recherche.DossierChoisiIllisible);
            // Une vieille copie restaurée remplacerait, à la sauvegarde suivante, celle du même jour qui n'a pas pu se lire :
            // un appui sur Entrée ne la restaure donc que si tout s'est lu.
            var reponse = confirmation.DemanderSansBase(
                question,
                avecUneCopie: demande is not null,
                fermerParDefaut: demande is null || recherche.CopiesNonLues || recherche.DossierChoisiIllisible);
            if (reponse == ReponseSansBase.OuvrirUneBaseVide)
            {
                return (Suite.OuvrirUneBaseVide, null);
            }

            if (reponse == ReponseSansBase.Fermer || demande is null)
            {
                return (Suite.Arreter, null);
            }
        }
        else if (demande is null)
        {
            return (Suite.Arreter, MessagesDuLancement.AvecLeDossierChoisi(
                recherche.CopiesNonLues ? MessagesDuLancement.RestaurationImpossible : MessagesDuLancement.AucuneCopieUtilisable,
                recherche.DossierChoisiIllisible));
        }
        else if (!confirmation.Confirmer(null, TextesDeLaRestauration.QuestionDuLancement(demande, TimeZoneInfo.Local, recherche.CopiesNonLues, recherche.DossierChoisiIllisible)))
        {
            return (Suite.Arreter, null);
        }

        var issue = Attendre(() => restauration.RestaurerAsync(demande, CancellationToken.None));
        return issue is IssueDeLaRestauration.Restauree or IssueDeLaRestauration.RestaureeDepuisUneBaseAbimee
            ? (Suite.OuvrirLaBaseRestauree, null)
            : (Suite.Arreter, etat == EtatDeLaBase.Absente ? MessagesDuLancement.RestaurationSansBaseImpossible : MessagesDuLancement.RestaurationImpossible);
    }

    // Sur un autre fil : le dialogue pose sur celui-ci le contexte de synchronisation de WinForms, qui bloquerait l'attente.
    private static void Attendre(Func<Task> action) => Task.Run(action).GetAwaiter().GetResult();

    private static T Attendre<T>(Func<Task<T>> action) => Task.Run(action).GetAwaiter().GetResult();
}
