// Une base disparue au lancement, dans la vraie fenêtre (ADR-0025), en version de test : le dialogue y est remplacé par un
// fichier du dossier de données, et un point d'arrêt permet de tuer l'exe à chaque étape. Le dossier de données est un
// dossier temporaire, jamais celui de l'utilisateur. L'exe se tue par son PID.
import { existsSync } from "node:fs";
import {
  copyFile,
  mkdir,
  mkdtemp,
  readdir,
  readFile,
  rm,
  stat,
  writeFile,
} from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { DatabaseSync } from "node:sqlite";
import type { Page } from "playwright-core";
import { afterAll, beforeAll, beforeEach, expect, test } from "vitest";
import {
  attendre,
  lancerLaFenetre,
  lancerSansFenetre,
} from "./outils/fenetre.ts";

const CONNECTEE = "Connectée à l'API locale.";
const QUESTION =
  /^Votre base a disparu\. Restaurer la copie du \d{1,2}(er)? [a-zéû]+ \d{4} à \d{2}:\d{2} \?$/u;

// Le même dossier de données sert à tous les tests, remis en état avant chacun : l'installation se tire de son chemin, et
// seules les copies de cette installation se proposent. La réserve garde la sauvegarde, qui porte A, et un journal WAL
// orphelin, resté d'une écriture d'après elle : rejoué sur la copie, il en changerait les données.
let dossier = "";
let reserve = "";

async function fichiers(chemin: string): Promise<string[]> {
  return existsSync(chemin) ? (await readdir(chemin)).sort() : [];
}

async function saisir(page: Page, entreprise: string, poste: string) {
  await page.getByRole("button", { name: "Nouvelle candidature" }).click();
  await page.getByLabel("Entreprise").fill(entreprise);
  await page.getByLabel("Poste").fill(poste);
  await page.getByLabel("Date et heure d'envoi").fill("2026-03-27T10:00");
  await page
    .getByRole("button", { name: "Enregistrer la candidature" })
    .click();
  await page
    .getByText(`Candidature enregistrée : ${poste}, chez ${entreprise}.`)
    .waitFor();
  await page.getByRole("row").nth(1).waitFor();
}

// La base relue par le SQLite de Node, l'exe arrêté : son contrôle d'intégrité, son mode de journal et ses postes.
function relire(): { integrite: string; journal: string; postes: string[] } {
  const base = new DatabaseSync(join(dossier, "sollicito.db"), {
    readOnly: true,
  });
  try {
    const integrite = (
      base.prepare("PRAGMA integrity_check").get() as {
        integrity_check: string;
      }
    ).integrity_check;
    const journal = (
      base.prepare("PRAGMA journal_mode").get() as { journal_mode: string }
    ).journal_mode;
    const lignes = base
      .prepare("SELECT Poste FROM Candidatures ORDER BY Poste")
      .all() as { Poste: string }[];
    return { integrite, journal, postes: lignes.map((ligne) => ligne.Poste) };
  } finally {
    base.close();
  }
}

async function questions(): Promise<string[]> {
  const fichier = join(dossier, "restaurations-demandees.txt");
  const lignes = existsSync(fichier)
    ? (await readFile(fichier, "utf8")).split(/\r?\n/u)
    : [];
  return lignes.filter((ligne) => ligne.startsWith("Votre base "));
}

async function repondre(reponse: "restaurer" | "base vide") {
  await writeFile(
    join(dossier, "restauration-a-confirmer.txt"),
    reponse,
    "utf8",
  );
}

// Les copies sont celles de la réserve, octet pour octet, sans une de plus ni fichier provisoire.
async function copiesInchangees() {
  const copies = await fichiers(join(reserve, "Sauvegardes"));
  expect(await fichiers(join(dossier, "Sauvegardes"))).toEqual(copies);
  for (const nom of copies) {
    expect(
      (await readFile(join(dossier, "Sauvegardes", nom))).equals(
        await readFile(join(reserve, "Sauvegardes", nom)),
      ),
    ).toBe(true);
  }
}

async function baseEtRestes(): Promise<string[]> {
  return (await fichiers(dossier)).filter((nom) =>
    nom.startsWith("sollicito."),
  );
}

beforeAll(async () => {
  dossier = await mkdtemp(join(tmpdir(), "sollicito-base-disparue-"));
  reserve = await mkdtemp(join(tmpdir(), "sollicito-base-disparue-reserve-"));
  const fenetre = await lancerLaFenetre({ dossierDeDonnees: dossier });
  try {
    const { page } = fenetre;
    await page.getByText(CONNECTEE).waitFor();
    await saisir(page, "Atelier Azur fictif", "Comptable A");
    await page.getByRole("button", { name: "Réglages" }).click();
    await page.getByRole("button", { name: "Sauvegarder maintenant" }).click();
    await page.getByText("Copie du jour faite.").waitFor();
    await page.getByRole("button", { name: "Tableau de bord" }).click();
    await saisir(page, "Beta Logistique fictif", "Chauffeur B");
  } finally {
    // Tuée, et non fermée : sa copie de fermeture referait la copie du jour, avec B.
    await fenetre.tuer();
  }

  // Un arrêt brutal laisse ce journal quand une écriture validée n'est pas encore reportée dans la base.
  const base = new DatabaseSync(join(dossier, "sollicito.db"));
  base.exec("PRAGMA wal_autocheckpoint = 0; UPDATE Candidatures SET Poste = 'Du journal orphelin'");
  await copyFile(join(dossier, "sollicito.db-wal"), join(reserve, "sollicito.db-wal"));
  base.close();
  expect((await stat(join(reserve, "sollicito.db-wal"))).size).toBeGreaterThan(
    0,
  );
  await mkdir(join(reserve, "Sauvegardes"));
  for (const nom of await fichiers(join(dossier, "Sauvegardes"))) {
    await copyFile(
      join(dossier, "Sauvegardes", nom),
      join(reserve, "Sauvegardes", nom),
    );
  }
  expect(await fichiers(join(reserve, "Sauvegardes"))).toHaveLength(1);
});

beforeEach(async () => {
  for (const nom of await fichiers(dossier)) {
    if (/^sollicito\.db|^sauvegardes\.json$|^Sauvegardes$|\.txt$/u.test(nom)) {
      await rm(join(dossier, nom), {
        recursive: true,
        force: true,
        maxRetries: 20,
        retryDelay: 250,
      });
    }
  }
  await copyFile(
    join(reserve, "sollicito.db-wal"),
    join(dossier, "sollicito.db-wal"),
  );
  await mkdir(join(dossier, "Sauvegardes"));
  for (const nom of await fichiers(join(reserve, "Sauvegardes"))) {
    await copyFile(
      join(reserve, "Sauvegardes", nom),
      join(dossier, "Sauvegardes", nom),
    );
  }
});

afterAll(async () => {
  for (const chemin of [dossier, reserve]) {
    await rm(chemin, {
      recursive: true,
      force: true,
      maxRetries: 20,
      retryDelay: 500,
    });
  }
});

test("« Restaurer » rend les données de la copie, et la fenêtre s'ouvre dans le même lancement", async () => {
  await repondre("restaurer");
  const fenetre = await lancerLaFenetre({ dossierDeDonnees: dossier });
  try {
    const { page } = fenetre;
    await page.getByText(CONNECTEE).waitFor();
    await page.getByRole("row").nth(1).waitFor();
    expect(await page.getByRole("cell", { name: "Comptable A" }).count()).toBe(
      1,
    );
    expect(await page.getByRole("cell", { name: "Chauffeur B" }).count()).toBe(
      0,
    );
    expect(await fenetre.fermer()).toBe(0);
  } finally {
    await fenetre.nettoyer();
  }

  const posees = await questions();
  expect(posees).toHaveLength(1);
  expect(posees[0]).toMatch(QUESTION);
  expect(relire()).toEqual({
    integrite: "ok",
    journal: "wal",
    postes: ["Comptable A"],
  });
  expect(await fichiers(join(dossier, "Sauvegardes"))).toEqual(
    await fichiers(join(reserve, "Sauvegardes")),
  );
});

test("« Ouvrir une base vide » ouvre la fenêtre, et garde toutes les copies jusqu'après sa fermeture", async () => {
  await repondre("base vide");
  const fenetre = await lancerLaFenetre({ dossierDeDonnees: dossier });
  try {
    const { page } = fenetre;
    await page.getByText(CONNECTEE).waitFor();
    await page.getByRole("button", { name: "Réglages" }).click();
    await page.getByRole("button", { name: "Sauvegarder maintenant" }).click();
    await page
      .getByText(
        "Votre base est vide : vos copies ont été gardées telles quelles.",
      )
      .waitFor();
    expect(await fenetre.fermer()).toBe(0);
  } finally {
    await fenetre.nettoyer();
  }

  expect(await questions()).toHaveLength(1);
  expect(relire()).toEqual({ integrite: "ok", journal: "wal", postes: [] });
  await copiesInchangees();
});

test("la question fermée, Sollicito se ferme sans rien créer, et le lancement suivant la repose", async () => {
  for (const attendues of [1, 2]) {
    const { code, sortieDErreur } =
      await lancerSansFenetre(dossier).attendreLaFin();
    expect(code).toBe(1);
    expect(sortieDErreur).toBe("");
    expect(await questions()).toHaveLength(attendues);
    // Ni base, ni reste : seul le journal orphelin est toujours là, intact.
    expect(await baseEtRestes()).toEqual(["sollicito.db-wal"]);
    expect(
      (await readFile(join(dossier, "sollicito.db-wal"))).equals(
        await readFile(join(reserve, "sollicito.db-wal")),
      ),
    ).toBe(true);
    await copiesInchangees();
  }
});

test("le dossier choisi débranché et aucune copie sur le disque, la question se pose sans rien créer, et « base vide » ouvre la fenêtre", async () => {
  await rm(join(dossier, "Sauvegardes"), { recursive: true });
  const reglages = join(dossier, "reglages.json");
  await writeFile(reglages, JSON.stringify({ dossierDesSauvegardes: join(dossier, "cle-debranchee") }), "utf8");
  try {
    // « restaurer » n'est pas une réponse à cette question : elle vaut une fermeture.
    await repondre("restaurer");
    const { code, sortieDErreur } = await lancerSansFenetre(dossier).attendreLaFin();
    expect(code).toBe(1);
    expect(sortieDErreur).toBe("");
    expect(await questions()).toEqual(["Votre base a disparu"]);
    expect(await baseEtRestes()).toEqual(["sollicito.db-wal"]);
    expect(existsSync(join(dossier, "Sauvegardes"))).toBe(false);

    await repondre("base vide");
    const fenetre = await lancerLaFenetre({ dossierDeDonnees: dossier });
    try {
      await fenetre.page.getByText(CONNECTEE).waitFor();
      expect(await fenetre.fermer()).toBe(0);
    } finally {
      await fenetre.nettoyer();
    }
    expect(await questions()).toHaveLength(2);
    expect(relire().postes).toEqual([]);
  } finally {
    await rm(reglages, { force: true });
  }
});

// Ce que l'arrêt laisse : la base absente, et la question revient, ou la base entière. Les deux premières étapes passent dès
// la recherche de la copie, avant la question. « PorteFermee » précède l'effacement du journal orphelin, « PendantLeRemplacement »
// tombe entre lui et le renommage, « BaseRemplacee » juste après le renommage.
const ETAPES: {
  etape: string;
  question: boolean;
  journal: boolean;
  restauree: boolean;
}[] = [
  {
    etape: "CopieDeTravailEcrite",
    question: false,
    journal: true,
    restauree: false,
  },
  {
    etape: "CopieDeTravailVerifiee",
    question: false,
    journal: true,
    restauree: false,
  },
  { etape: "PorteFermee", question: true, journal: true, restauree: false },
  {
    etape: "PendantLeRemplacement",
    question: true,
    journal: false,
    restauree: false,
  },
  { etape: "BaseRemplacee", question: true, journal: false, restauree: true },
];

test.each(ETAPES)(
  "un arrêt brutal à l'étape $etape laisse la base absente, et la question revient, ou la base entière",
  async ({ etape, question, journal, restauree }) => {
    await repondre("restaurer");
    const arretee = lancerSansFenetre(dossier, {
      SOLLICITO_TEST_ARRET_RESTAURATION: etape,
    });
    try {
      for (
        let essai = 1;
        !existsSync(join(dossier, "restauration-arretee.txt"));
        essai++
      ) {
        expect(essai, "l'étape n'a pas été atteinte").toBeLessThan(240);
        await attendre(125);
      }
    } finally {
      await arretee.tuer();
    }
    expect(
      await readFile(join(dossier, "restauration-arretee.txt"), "utf8"),
    ).toBe(etape);
    expect(await questions()).toHaveLength(question ? 1 : 0);
    expect(existsSync(join(dossier, "sollicito.db"))).toBe(restauree);
    expect(existsSync(join(dossier, "sollicito.db-wal"))).toBe(journal);
    await rm(join(dossier, "restauration-a-confirmer.txt"));

    if (restauree) {
      // La base est entière : la fenêtre s'ouvre, sans autre question, et la remet en mode WAL.
      const relancee = await lancerLaFenetre({ dossierDeDonnees: dossier });
      try {
        await relancee.page.getByText(CONNECTEE).waitFor();
        await relancee.page.getByRole("row").nth(1).waitFor();
        expect(await relancee.fermer()).toBe(0);
      } finally {
        await relancee.nettoyer();
      }
      expect(await questions()).toHaveLength(1);
      expect(relire()).toEqual({
        integrite: "ok",
        journal: "wal",
        postes: ["Comptable A"],
      });
    } else {
      expect((await lancerSansFenetre(dossier).attendreLaFin()).code).toBe(1);
      expect(await questions()).toHaveLength(question ? 2 : 1);
      // La copie de travail de l'arrêt est retirée.
      expect(await baseEtRestes()).toEqual(journal ? ["sollicito.db-wal"] : []);
      await copiesInchangees();
    }
  },
);
