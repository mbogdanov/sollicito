using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Sollicito.Api.Tests.Outils;
using Sollicito.Application.Sauvegardes;
using Sollicito.Infrastructure.Persistance;
using static Sollicito.Api.Tests.Outils.AppelsDesSauvegardes;

namespace Sollicito.Api.Tests;

/// <summary>
/// Une base sans aucune donnée n'efface aucune sauvegarde (ADR-0025) : la base a disparu et Sollicito en a refait une vide,
/// ou Windows a été réinstallé sous le même nom. Les copies du jour de cette installation restent telles quelles, octet pour
/// octet, jusqu'à la première donnée. Dossiers temporaires et données fictives.
/// </summary>
public sealed class BaseVideEtCopiesTests : IAsyncLifetime
{
    private static readonly DateOnly Le18 = new(2026, 11, 18);

    private readonly string _dossier = Directory.CreateTempSubdirectory("sollicito-tests-").FullName;
    private readonly string _cle = Directory.CreateTempSubdirectory("sollicito-tests-cle-").FullName;

    private DossierDeLaBase DossierDeLaBase => new(_dossier);

    private string ParDefaut => DossierDeLaBase.DossierDesSauvegardes;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await SupprimerAsync(_dossier);
        await SupprimerAsync(_cle);
    }

    [Fact]
    public async Task Une_base_disparue_laisse_la_copie_du_jour_telle_quelle_a_la_demande_et_a_la_fermeture()
    {
        await UneSeanceAsync("Comptable A");
        var avant = Empreintes(ParDefaut);
        Assert.Equal(["Comptable A"], PostesDe(Path.Combine(ParDefaut, Assert.Single(avant).Key)));
        await EffacerLaBaseAsync();

        var capture = new CaptureDesJournaux();
        await using (var api = await LancerSurAsync(_dossier, new HorlogeDeTest(), builder => builder.ConfigureLogging(journaux => journaux.AddProvider(capture))))
        {
            Assert.Null((await api.AttendreLaPremiereVerificationAsync()).Echec);
            Assert.Empty(await api.ListerAsync());
            // Demandée par l'utilisateur, elle ne remplace rien non plus, et ne lève aucune alerte.
            var etat = await api.SauvegarderMaintenantAsync();
            Assert.Null(etat["echec"]);
            Assert.True(etat["copiesGardeesTellesQuelles"]!.GetValue<bool>());
            Assert.Equal(avant, Empreintes(ParDefaut));
        }

        Assert.Equal(avant, Empreintes(ParDefaut));
        Assert.DoesNotContain(capture.Entrees, entree => entree.Contains("Copie du jour faite", StringComparison.Ordinal));
        Assert.Contains(capture.Entrees, entree => entree.Contains("La base ne porte aucune donnée", StringComparison.Ordinal));
        Assert.DoesNotContain(capture.Entrees, entree => entree.Contains(_dossier, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task L_etat_dit_si_la_derniere_demande_a_laisse_les_copies_telles_quelles()
    {
        await using var api = await LancerSurAsync(_dossier, new HorlogeDeTest());
        // Une première installation fait sa copie, même vide.
        Assert.False((await api.AttendreLaPremiereVerificationAsync()).CopiesGardeesTellesQuelles);
        Assert.Equal([api.CopieDuJour(Le18)], Fichiers(ParDefaut));

        Assert.True((await api.SauvegarderMaintenantAsync())["copiesGardeesTellesQuelles"]!.GetValue<bool>());

        await api.EnregistrerAvecSuccesAsync("Atelier Azur fictif", "Comptable A", "2026-11-02T09:00");
        Assert.False((await api.SauvegarderMaintenantAsync())["copiesGardeesTellesQuelles"]!.GetValue<bool>());
        Assert.Equal(["Comptable A"], PostesDe(Path.Combine(ParDefaut, api.CopieDuJour(Le18))));
    }

    [Fact]
    public async Task Une_reinstallation_le_meme_jour_adopte_le_dossier_choisi_de_nouveau_sans_changer_ses_copies()
    {
        await using (var api = await LancerSurAsync(_dossier, new HorlogeDeTest()))
        {
            await api.AttendreLaPremiereVerificationAsync();
            await api.EnregistrerAvecSuccesAsync("Atelier Azur fictif", "Comptable A", "2026-11-02T09:00");
            Assert.Equal(IssueDuChoix.Choisi, await api.Sauvegardes().ChoisirLeDossierAsync(_cle, TestContext.Current.CancellationToken));
        }

        var avant = Empreintes(_cle);
        Assert.Equal(["Comptable A"], PostesDe(Path.Combine(_cle, Assert.Single(avant).Key)));
        await SupprimerAsync(_dossier);
        Directory.CreateDirectory(_dossier);

        await using (var reinstallee = await LancerSurAsync(_dossier, new HorlogeDeTest()))
        {
            await reinstallee.AttendreLaPremiereVerificationAsync();
            Assert.Equal(IssueDuChoix.Choisi, await reinstallee.Sauvegardes().ChoisirLeDossierAsync(_cle, TestContext.Current.CancellationToken));

            var etat = reinstallee.Sauvegardes().Etat;
            Assert.Equal((_cle, false, null), (etat.Dossier, etat.ParDefaut, etat.Echec));
            Assert.Equal(avant, Empreintes(_cle));
        }

        Assert.Equal(avant, Empreintes(_cle));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task Un_dossier_ou_rien_ne_s_ecrit_est_refuse_meme_quand_une_base_vide_n_y_changerait_rien()
    {
        await using var api = await LancerSurAsync(_dossier, new HorlogeDeTest());
        await api.AttendreLaPremiereVerificationAsync();
        await File.WriteAllTextAsync(Path.Combine(_cle, api.CopieDuJour(Le18)), "fictif", TestContext.Current.CancellationToken);
        var avant = Empreintes(_cle);
        var cle = new DirectoryInfo(_cle);
        var refus = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        var droits = cle.GetAccessControl();
        droits.AddAccessRule(refus);
        cle.SetAccessControl(droits);
        try
        {
            Assert.Equal(IssueDuChoix.Refuse, await api.Sauvegardes().ChoisirLeDossierAsync(_cle, TestContext.Current.CancellationToken));
        }
        finally
        {
            droits.RemoveAccessRule(refus);
            cle.SetAccessControl(droits);
        }

        Assert.Equal((ParDefaut, true), (api.Sauvegardes().Etat.Dossier, api.Sauvegardes().Etat.ParDefaut));
        Assert.Equal(avant, Empreintes(_cle));
    }

    [Fact]
    public async Task Une_base_vide_pendant_plus_de_sept_jours_n_efface_ni_n_ajoute_aucune_copie()
    {
        var horloge = new HorlogeDeTest();
        for (var jour = 0; jour < PlanDesCopies.CopiesDuJourGardees; jour++)
        {
            await UneSeanceAsync($"Poste {jour}", horloge);
            horloge.Avancer(TimeSpan.FromDays(1));
        }

        var avant = Empreintes(ParDefaut);
        Assert.Equal(PlanDesCopies.CopiesDuJourGardees, avant.Count);
        await EffacerLaBaseAsync();

        for (var jour = 0; jour <= PlanDesCopies.CopiesDuJourGardees; jour++)
        {
            await UneSeanceAsync(poste: null, horloge);
            Assert.Equal(avant, Empreintes(ParDefaut));
            horloge.Avancer(TimeSpan.FromDays(1));
        }

        // La première donnée remet les copies en marche : celle du jour se fait, et la rotation reprend.
        await UneSeanceAsync("Poste neuf", horloge);
        var apres = Empreintes(ParDefaut);
        Assert.Equal(PlanDesCopies.CopiesDuJourGardees, apres.Count);
        var neuve = Assert.Single(apres.Keys.Except(avant.Keys));
        Assert.Equal(["Poste neuf"], PostesDe(Path.Combine(ParDefaut, neuve)));
    }

    [Fact]
    public async Task Changer_d_ordinateur_par_un_dossier_commun_rend_tout_le_suivi()
    {
        // La sauvegarde de l'ancien poste, sur une clé, se choisit puis se restaure sur le neuf.
        await using (var ancien = await LancerSurAsync(_dossier, new HorlogeDeTest()))
        {
            await ancien.AttendreLaPremiereVerificationAsync();
            await ancien.EnregistrerAvecSuccesAsync("Atelier Azur fictif", "Comptable A", "2026-11-02T09:00");
            await ancien.EnregistrerAvecSuccesAsync("Beta Logistique fictif", "Chauffeur B", "2026-11-03T09:00");
            Assert.Equal(IssueDuChoix.Choisi, await ancien.Sauvegardes().ChoisirLeDossierAsync(_cle, TestContext.Current.CancellationToken));
        }

        var copie = Assert.Single(Fichiers(_cle));
        var neufDossier = Directory.CreateTempSubdirectory("sollicito-tests-").FullName;
        try
        {
            await using var neuf = await LancerSurAsync(neufDossier, new HorlogeDeTest());
            await neuf.AttendreLaPremiereVerificationAsync();
            Assert.Equal(IssueDuChoix.Choisi, await neuf.Sauvegardes().ChoisirLeDossierAsync(_cle, TestContext.Current.CancellationToken));

            var proposee = neuf.Copie(copie);
            Assert.Equal(SorteDeCopie.DuJourDUneAutreInstallation, proposee.Sorte);
            Assert.Equal(IssueDeLaRestauration.Restauree, await neuf.RestaurerAsync(proposee));
            Assert.Equal(["Chauffeur B", "Comptable A"], (await neuf.ListerAsync()).Select(candidature => candidature!["poste"]!.GetValue<string>()).Order(StringComparer.Ordinal));
        }
        finally
        {
            await SupprimerAsync(neufDossier);
        }
    }

    // Un lancement, une candidature si le test en donne une, puis la fermeture et sa copie.
    private async Task UneSeanceAsync(string? poste, HorlogeDeTest? horloge = null)
    {
        await using var api = await LancerSurAsync(_dossier, horloge ?? new HorlogeDeTest());
        Assert.Null((await api.AttendreLaPremiereVerificationAsync()).Echec);
        if (poste is not null)
        {
            await api.EnregistrerAvecSuccesAsync("Atelier Azur fictif", poste, "2026-11-02T09:00");
        }
    }

    // La base et ses journaux effacés, comme par un outil de nettoyage : les copies et les réglages restent.
    private async Task EffacerLaBaseAsync()
    {
        foreach (var suffixe in new[] { "", "-wal", "-shm" })
        {
            await EffacerAsync(DossierDeLaBase.Fichier + suffixe);
        }
    }

    private static SortedDictionary<string, string> Empreintes(string dossier) =>
        new(Fichiers(dossier).ToDictionary(nom => nom, nom => Convert.ToHexString(SHA256.HashData(Octets(Path.Combine(dossier, nom))))), StringComparer.Ordinal);
}
