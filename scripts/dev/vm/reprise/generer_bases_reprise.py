# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Essai de la reprise de données en machines virtuelles (docs/essai-machines-virtuelles.md).
# Fabrique des « anciens logiciels » FICTIFS, chacun avec sa propre organisation (noms de tables et de colonnes, formats), pour vérifier
# que l'assistant de reprise trouve la base en place et propose la bonne correspondance quel que soit son type. Toutes les données sont
# inventées (graine fixe : même résultat à chaque lancement). Aucune donnée réelle de patient.
#
#   python generer_bases_reprise.py <dossier de sortie>
#
# Produit, dans le dossier de sortie :
#   fichiers/sqlite/pharmasoft.db           SQLite, base AVEC ANOMALIES (contrôles bloquants à constater)
#   fichiers/sqlite/abrege.db               SQLite, noms abrégés (prd, stk, fou, cli ; prd_des, fou_rsoc…)
#   fichiers/sqlite/illisible.db            SQLite, noms illisibles (T1 à T4, colonnes C1, C2…) : contenu et liens seuls
#   fichiers/csv/*.csv                      exports CSV en ANSI (cp1252), séparateur « ; », virgule décimale, dates jj/mm/aaaa
#   fichiers/excel/export-officine.xlsx     une feuille par type de données
#   fichiers/dbase/*.DBF                    tables dBase III (noms de colonnes de 10 caractères au plus)
#   sql/postgres_tiers.sql                  PostgreSQL, organisation à table de tiers commune (tiers clients + fournisseurs, codes-barres à part)
#   sql/sqlserver_gestpharma.sql            SQL Server, préfixes T_ et noms de colonnes en majuscules
#   sql/mariadb_officine.sql                MariaDB, noms anglais
#   sql/firebird_medic.sql                  Firebird, noms abrégés en majuscules
#   sql/access_medicaments.sql              Access .accdb, noms français avec espaces et accents (construit par construire_access.ps1)
#   sql/access_ancien.sql                   Access .mdb (format 2000), préfixes tbl
#   attendus.md                             totaux attendus par base (vérification R-06)
import datetime as dt
import json
import os
import random
import sqlite3
import struct
import sys
import zipfile
from xml.sax.saxutils import escape

AUJOURDHUI = dt.date(2026, 12, 18)
R = random.Random(20261218)

DCI = [("PARACETAMOL", ["500 MG", "1 G"], ["CP", "CP EFF", "SUPPO"]), ("AMOXICILLINE", ["500 MG", "1 G"], ["GELULE", "CP"]),
       ("IBUPROFENE", ["200 MG", "400 MG"], ["CP", "SIROP"]), ("METFORMINE", ["500 MG", "850 MG", "1000 MG"], ["CP"]),
       ("AMLODIPINE", ["5 MG", "10 MG"], ["CP"]), ("OMEPRAZOLE", ["20 MG"], ["GELULE"]), ("SALBUTAMOL", ["100 MCG"], ["AEROSOL"]),
       ("ATORVASTATINE", ["10 MG", "20 MG", "40 MG"], ["CP"]), ("LOSARTAN", ["50 MG", "100 MG"], ["CP"]), ("DICLOFENAC", ["50 MG", "75 MG"], ["CP", "GEL"]),
       ("CETIRIZINE", ["10 MG"], ["CP", "SIROP"]), ("AZITHROMYCINE", ["250 MG", "500 MG"], ["CP"]), ("CIPROFLOXACINE", ["500 MG"], ["CP"]),
       ("BISOPROLOL", ["5 MG", "10 MG"], ["CP"]), ("GLIBENCLAMIDE", ["5 MG"], ["CP"]), ("INSULINE GLARGINE", ["100 UI/ML"], ["STYLO"]),
       ("LEVOTHYROXINE", ["50 MCG", "100 MCG"], ["CP"]), ("PREDNISOLONE", ["5 MG", "20 MG"], ["CP"]), ("FER SULFATE", ["80 MG"], ["CP"]),
       ("VITAMINE C", ["500 MG", "1 G"], ["CP EFF"]), ("DOMPERIDONE", ["10 MG"], ["CP", "SIROP"]), ("LORATADINE", ["10 MG"], ["CP"]),
       ("BROMAZEPAM", ["6 MG"], ["CP"]), ("ALPRAZOLAM", ["0.25 MG", "0.5 MG"], ["CP"]), ("TRAMADOL", ["50 MG"], ["GELULE"]),
       ("SPASFON", ["80 MG"], ["CP"]), ("SMECTA", ["3 G"], ["SACHET"]), ("BETADINE", ["10 %"], ["SOLUTION"]),
       ("CREME HYDRATANTE", ["50 ML"], ["TUBE"]), ("SERUM PHYSIOLOGIQUE", ["5 ML"], ["UNIDOSE"])]
PSYCHO = {"BROMAZEPAM", "ALPRAZOLAM", "TRAMADOL"}
CONDIT = ["B/10", "B/20", "B/30", "FL/100ML", "B/1"]
GROSSISTES = ["SOCIETE MEDI-DISTRIB SARL", "PHARMA NORD DISTRIBUTION", "ALGERIE PHARMA GROS", "SANTE PLUS GROSSISTE",
              "DISTRIMED EST", "BIOPHARM REPARTITION", "OUEST MEDICAL SPA", "HODNA PHARM"]
NOMS = ["BENALI", "HADDAD", "MANSOURI", "BOUZID", "CHERIF", "KACI", "SAIDI", "BRAHIMI", "MEZIANE", "TOUATI", "AMRANI", "BELKACEM",
        "ZERROUKI", "LARBI", "OUALI", "DJEBBAR", "REZKI", "FERHAT", "GUERFI", "SLIMANI"]
PRENOMS = ["AMINA", "KARIM", "SAMIR", "NADIA", "YACINE", "LEILA", "MOURAD", "SOUAD", "RIAD", "FATIMA", "OMAR", "HOURIA", "SOFIANE", "MERIEM"]


def ean13(base12: str) -> str:
    s = sum(int(c) * (3 if i % 2 else 1) for i, c in enumerate(base12))
    return base12 + str((10 - s % 10) % 10)


def fabriquer():
    produits, lots, fournisseurs, clients, chifa = [], [], [], [], []
    n = 0
    for dci, doses, formes in DCI:
        for dose in doses:
            for forme in formes:
                n += 1
                pa = round(R.uniform(60, 1800), 2)
                produits.append({
                    "ref": f"P{n:05d}", "nom": f"{dci} {dose} {forme} {R.choice(CONDIT)}", "dci": dci, "dosage": dose, "forme": forme,
                    "ean": ean13("613" + f"{R.randrange(10**9):09d}") if R.random() > 0.08 else "",
                    "amm": f"{R.randrange(10, 99)}/{R.randrange(10, 99)}/{R.randrange(10, 99)}{R.choice('ABCDEFGH')}{R.randrange(100, 999)}/{R.randrange(10, 99)}",
                    "pa": pa, "pv": round(pa * R.uniform(1.2, 1.5), 2), "classe": "psychotrope" if dci in PSYCHO else ""})
    for i, g in enumerate(GROSSISTES, 1):
        fournisseurs.append({"ref": f"F{i:03d}", "nom": g, "tel": f"0{R.choice('23')}{R.randrange(10**7, 10**8)}",
                             "solde": round(R.choice([0, 0, R.uniform(5000, 450000)]), 2)})
    for p in produits:
        for k in range(R.choice([0, 1, 1, 2, 2, 3])):
            per = AUJOURDHUI + dt.timedelta(days=R.randrange(-60, 900))
            lots.append({"ref_produit": p["ref"], "lot": f"L{R.randrange(10**5, 10**6)}{chr(65 + k)}", "peremption": per,
                         "qte": R.randrange(1, 120), "frs": R.choice(fournisseurs)["ref"], "pa": round(p["pa"] * R.uniform(0.95, 1.05), 2)})
    for i in range(1, 46):
        clients.append({"ref": f"C{i:04d}", "nom": R.choice(NOMS), "prenom": R.choice(PRENOMS),
                        "tel": f"0{R.choice('567')}{R.randrange(10**7, 10**8)}",
                        "assure": f"{R.randrange(10**11, 10**12)}" if R.random() > 0.3 else "",
                        "credit": round(R.choice([0, 0, 0, R.uniform(200, 35000)]), 2)})
    for i in range(1, 61):
        tot = round(R.uniform(800, 25000), 2)
        part = round(tot * R.choice([0.8, 1.0]), 2)
        c = R.choice(clients)
        chifa.append({"facture": f"{2026}{i:06d}", "date": AUJOURDHUI - dt.timedelta(days=R.randrange(1, 700)),
                      "assure": c["assure"] or f"{R.randrange(10**11, 10**12)}", "nom": f"{c['nom']} {c['prenom']}",
                      "total": tot, "part_chifa": part, "part_assure": round(tot - part, 2), "organisme": R.choice(["CNAS", "CASNOS"])})
    return {"produits": produits, "lots": lots, "fournisseurs": fournisseurs, "clients": clients, "chifa": chifa}


def totaux(d):
    return {"produits": len(d["produits"]), "lots": len(d["lots"]), "unites": sum(l["qte"] for l in d["lots"]),
            "valeur_stock_pa": round(sum(l["qte"] * l["pa"] for l in d["lots"]), 2),
            "credits_clients": round(sum(c["credit"] for c in d["clients"]), 2), "clients": len(d["clients"]),
            "dettes_grossistes": round(sum(f["solde"] for f in d["fournisseurs"]), 2), "grossistes": len(d["fournisseurs"]),
            "factures_chifa": len(d["chifa"])}


def q(v):
    """Littéral SQL standard."""
    if v is None or v == "":
        return "NULL"
    if isinstance(v, (int, float)):
        return repr(v)
    if isinstance(v, dt.date):
        return f"'{v.isoformat()}'"
    return "'" + str(v).replace("'", "''") + "'"


def inserts(table, colonnes, lignes, citer=lambda n: n, par=50):
    out = []
    for i in range(0, len(lignes), par):
        bloc = lignes[i:i + par]
        valeurs = ",\n".join("(" + ", ".join(q(v) for v in l) + ")" for l in bloc)
        out.append(f"INSERT INTO {table} ({', '.join(citer(c) for c in colonnes)}) VALUES\n{valeurs};")
    return "\n".join(out)


# ---- PostgreSQL, organisation à table de tiers commune ---------------------------------------------------------
def sql_postgres(d):
    s = ["-- Base fictive d'essai de reprise, organisation à table de tiers commune (PostgreSQL). Données inventées.",
         "CREATE TABLE produits (code_pdt varchar(14) PRIMARY KEY, designas_pdt varchar(200), dosage varchar(50), cd_forme varchar(14),"
         " condit varchar(50), psychotrope smallint, shp_pdt numeric(11,2), prix_vente_pdt numeric(11,2), n_enregistrement varchar(30), pdt_archive smallint);",
         "CREATE TABLE produits_codes_barre (code_pdt varchar(14) NOT NULL, code_barre_pdt varchar(50) NOT NULL);",
         "CREATE TABLE stock_produits (code_entree varchar(14), code_pdt varchar(14), numero_lot varchar(50), date_peremption date,"
         " qte_stock numeric(6,0), prix_achat numeric(11,2), prix_vente numeric(11,2), code_tiers varchar(14));",
         "CREATE TABLE tiers (code_tiers varchar(14) PRIMARY KEY, type_tiers character(1), designas_tiers varchar(350), designas2_tiers varchar(350),"
         " tel1 varchar(20), num_piece_id varchar(200), impaye_initial numeric(11,2), s_operation numeric(18,2), s_paiement numeric(18,2), reste_du numeric(18,2));",
         "CREATE TABLE ventes_chifa (num_facture varchar(20) PRIMARY KEY, date_vente date, num_assure varchar(20), nom_assure varchar(200),"
         " mnt_total numeric(11,2), part_cnas numeric(11,2), part_assure numeric(11,2), caisse_assurance varchar(10));"]
    s.append(inserts("produits", ["code_pdt", "designas_pdt", "dosage", "cd_forme", "condit", "psychotrope", "shp_pdt", "prix_vente_pdt", "n_enregistrement", "pdt_archive"],
                     [[p["ref"], p["nom"], p["dosage"], p["forme"], p["nom"].split()[-1], 1 if p["classe"] else 0, p["pa"], p["pv"], p["amm"], 0] for p in d["produits"]]))
    s.append(inserts("produits_codes_barre", ["code_pdt", "code_barre_pdt"], [[p["ref"], p["ean"]] for p in d["produits"] if p["ean"]]))
    s.append(inserts("stock_produits", ["code_entree", "code_pdt", "numero_lot", "date_peremption", "qte_stock", "prix_achat", "prix_vente", "code_tiers"],
                     [[f"E{i:06d}", l["ref_produit"], l["lot"], l["peremption"], l["qte"], l["pa"], None, l["frs"]] for i, l in enumerate(d["lots"], 1)]))
    tiers = [[f["ref"], "F", f["nom"], None, f["tel"], None, 0, f["solde"], 0, f["solde"]] for f in d["fournisseurs"]]
    tiers += [[c["ref"], "C", c["nom"], c["prenom"], c["tel"], c["assure"], 0, c["credit"], 0, c["credit"]] for c in d["clients"]]
    s.append(inserts("tiers", ["code_tiers", "type_tiers", "designas_tiers", "designas2_tiers", "tel1", "num_piece_id", "impaye_initial", "s_operation", "s_paiement", "reste_du"], tiers))
    s.append(inserts("ventes_chifa", ["num_facture", "date_vente", "num_assure", "nom_assure", "mnt_total", "part_cnas", "part_assure", "caisse_assurance"],
                     [[c["facture"], c["date"], c["assure"], c["nom"], c["total"], c["part_chifa"], c["part_assure"], c["organisme"]] for c in d["chifa"]]))
    # Vues prêtes à reprendre : un ancien logiciel réel n'en a pas, mais elles permettent de tester le choix d'une vue plutôt qu'une table
    s.append("CREATE VIEW v_clients AS SELECT code_tiers, designas_tiers AS nom, designas2_tiers AS prenom, tel1, num_piece_id, reste_du FROM tiers WHERE type_tiers = 'C';")
    s.append("CREATE VIEW v_fournisseurs AS SELECT code_tiers, designas_tiers AS raison_sociale, tel1, reste_du FROM tiers WHERE type_tiers = 'F';")
    return "\n".join(s) + "\n"


# ---- SQL Server ----------------------------------------------------------------------------------------
def sql_sqlserver(d):
    # Dates « aaaa-mm-jj » : lues comme aaaa-jj-mm par un SQL Server en français sans SET DATEFORMAT (constaté le 2026-12-18)
    s = ["-- Base fictive d'essai de reprise (SQL Server). Données inventées.\nSET DATEFORMAT ymd;",
         "CREATE TABLE dbo.T_ARTICLE (ART_ID int PRIMARY KEY, ART_LIBELLE nvarchar(200) NOT NULL, ART_EAN13 varchar(13) NULL, ART_AMM varchar(30) NULL,"
         " ART_DOSAGE nvarchar(50), ART_FORME nvarchar(50), ART_PPA decimal(11,2), ART_PA decimal(11,2), ART_TABLEAU nvarchar(20));",
         "CREATE TABLE dbo.T_LOT (LOT_ID int IDENTITY PRIMARY KEY, LOT_ART_ID int NOT NULL, LOT_NUM varchar(30), LOT_DLU datetime, LOT_QTE int, LOT_PA decimal(11,2), LOT_FRS_CODE varchar(10));",
         "CREATE TABLE dbo.T_FRS (FRS_CODE varchar(10) PRIMARY KEY, FRS_RAISON nvarchar(200), FRS_TEL varchar(20), FRS_SOLDE decimal(14,2));",
         "CREATE TABLE dbo.T_CLIENT (CLI_NUM int PRIMARY KEY, CLI_NOM nvarchar(100), CLI_PRENOM nvarchar(100), CLI_GSM varchar(20), CLI_NSS varchar(20), CLI_CREDIT decimal(14,2));",
         "CREATE TABLE dbo.T_FACT_CHIFA (FACT_NUM varchar(20) PRIMARY KEY, FACT_DATE datetime, FACT_NSS varchar(20), FACT_MALADE nvarchar(200), FACT_TTC decimal(11,2), FACT_CNAS decimal(11,2), FACT_TICKET decimal(11,2));"]
    ident = {p["ref"]: i for i, p in enumerate(d["produits"], 1)}
    s.append(inserts("dbo.T_ARTICLE", ["ART_ID", "ART_LIBELLE", "ART_EAN13", "ART_AMM", "ART_DOSAGE", "ART_FORME", "ART_PPA", "ART_PA", "ART_TABLEAU"],
                     [[ident[p["ref"]], p["nom"], p["ean"], p["amm"], p["dosage"], p["forme"], p["pv"], p["pa"], "PSYCHOTROPE" if p["classe"] else None] for p in d["produits"]]))
    s.append(inserts("dbo.T_LOT", ["LOT_ART_ID", "LOT_NUM", "LOT_DLU", "LOT_QTE", "LOT_PA", "LOT_FRS_CODE"],
                     [[ident[l["ref_produit"]], l["lot"], l["peremption"], l["qte"], l["pa"], l["frs"]] for l in d["lots"]]))
    s.append(inserts("dbo.T_FRS", ["FRS_CODE", "FRS_RAISON", "FRS_TEL", "FRS_SOLDE"], [[f["ref"], f["nom"], f["tel"], f["solde"]] for f in d["fournisseurs"]]))
    s.append(inserts("dbo.T_CLIENT", ["CLI_NUM", "CLI_NOM", "CLI_PRENOM", "CLI_GSM", "CLI_NSS", "CLI_CREDIT"],
                     [[int(c["ref"][1:]), c["nom"], c["prenom"], c["tel"], c["assure"], c["credit"]] for c in d["clients"]]))
    s.append(inserts("dbo.T_FACT_CHIFA", ["FACT_NUM", "FACT_DATE", "FACT_NSS", "FACT_MALADE", "FACT_TTC", "FACT_CNAS", "FACT_TICKET"],
                     [[c["facture"], c["date"], c["assure"], c["nom"], c["total"], c["part_chifa"], c["part_assure"]] for c in d["chifa"]]))
    # SQL Server : pas de lot de plus de 1000 lignes par INSERT ; GO entre les blocs pour sqlcmd
    return "\nGO\n".join(s) + "\nGO\n"


# ---- MariaDB, noms anglais -----------------------------------------------------------------------------
def sql_mariadb(d):
    s = ["-- Base fictive d'essai de reprise (MariaDB). Données inventées.",
         "CREATE TABLE items (item_id varchar(10) PRIMARY KEY, item_name varchar(200), barcode varchar(13), strength varchar(50), dosage_form varchar(50),"
         " retail_price decimal(11,2), unit_cost decimal(11,2), controlled tinyint) DEFAULT CHARSET=utf8mb4;",
         "CREATE TABLE batches (batch_id int AUTO_INCREMENT PRIMARY KEY, item_id varchar(10), batch_no varchar(30), expiry_date date, quantity int, cost decimal(11,2), supplier_id varchar(10)) DEFAULT CHARSET=utf8mb4;",
         "CREATE TABLE suppliers (supplier_id varchar(10) PRIMARY KEY, company varchar(200), phone varchar(20), balance_due decimal(14,2)) DEFAULT CHARSET=utf8mb4;",
         "CREATE TABLE customers (customer_id varchar(10) PRIMARY KEY, last_name varchar(100), first_name varchar(100), mobile varchar(20), insurance_no varchar(20), credit decimal(14,2)) DEFAULT CHARSET=utf8mb4;"]
    s.append(inserts("items", ["item_id", "item_name", "barcode", "strength", "dosage_form", "retail_price", "unit_cost", "controlled"],
                     [[p["ref"], p["nom"], p["ean"], p["dosage"], p["forme"], p["pv"], p["pa"], 1 if p["classe"] else 0] for p in d["produits"]]))
    s.append(inserts("batches", ["item_id", "batch_no", "expiry_date", "quantity", "cost", "supplier_id"],
                     [[l["ref_produit"], l["lot"], l["peremption"], l["qte"], l["pa"], l["frs"]] for l in d["lots"]]))
    s.append(inserts("suppliers", ["supplier_id", "company", "phone", "balance_due"], [[f["ref"], f["nom"], f["tel"], f["solde"]] for f in d["fournisseurs"]]))
    s.append(inserts("customers", ["customer_id", "last_name", "first_name", "mobile", "insurance_no", "credit"],
                     [[c["ref"], c["nom"], c["prenom"], c["tel"], c["assure"], c["credit"]] for c in d["clients"]]))
    return "\n".join(s) + "\n"


# ---- Firebird, noms abrégés ----------------------------------------------------------------------------
def sql_firebird(d):
    # isql de Firebird : une instruction par INSERT (pas d'INSERT à plusieurs lignes), COMMIT à la fin
    s = ["-- Base fictive d'essai de reprise (Firebird). Données inventées.",
         "CREATE TABLE MEDIC (CODMED VARCHAR(10) NOT NULL PRIMARY KEY, LIBMED VARCHAR(200), GENCOD VARCHAR(13), NUMENR VARCHAR(30), PPA NUMERIC(11,2), PRIXACH NUMERIC(11,2), PSYCHO SMALLINT);",
         "CREATE TABLE STK (CODMED VARCHAR(10), NLOT VARCHAR(30), DDP DATE, QTE INTEGER, PAMP NUMERIC(11,2), CODFRS VARCHAR(10));",
         "CREATE TABLE FOURN (CODFRS VARCHAR(10) NOT NULL PRIMARY KEY, NOMFRS VARCHAR(200), TELFRS VARCHAR(20), DETTE NUMERIC(14,2));",
         "CREATE TABLE MALADES (NUMCLI VARCHAR(10) NOT NULL PRIMARY KEY, NOMCLI VARCHAR(100), PRENOMCLI VARCHAR(100), TELCLI VARCHAR(20), NUMASSURE VARCHAR(20), CREDIT NUMERIC(14,2));"]
    for p in d["produits"]:
        s.append(f"INSERT INTO MEDIC VALUES ({q(p['ref'])}, {q(p['nom'])}, {q(p['ean'])}, {q(p['amm'])}, {p['pv']}, {p['pa']}, {1 if p['classe'] else 0});")
    for l in d["lots"]:
        s.append(f"INSERT INTO STK VALUES ({q(l['ref_produit'])}, {q(l['lot'])}, {q(l['peremption'])}, {l['qte']}, {l['pa']}, {q(l['frs'])});")
    for f in d["fournisseurs"]:
        s.append(f"INSERT INTO FOURN VALUES ({q(f['ref'])}, {q(f['nom'])}, {q(f['tel'])}, {f['solde']});")
    for c in d["clients"]:
        s.append(f"INSERT INTO MALADES VALUES ({q(c['ref'])}, {q(c['nom'])}, {q(c['prenom'])}, {q(c['tel'])}, {q(c['assure'])}, {c['credit']});")
    s.append("COMMIT;")
    return "\n".join(s) + "\n"


# ---- Access : une instruction par ligne (le pilote Access n'accepte ni plusieurs lignes par INSERT ni « ; » enchaînés) ---------
def sql_access(d, style):
    br = lambda n: f"[{n}]"
    if style == "accdb":
        t = {"p": "Médicaments", "l": "Lots en stock", "f": "Grossistes", "c": "Clients"}
        cp = ["N°", "Désignation", "Code barre", "N° enregistrement", "Prix public", "Prix d'achat", "Tableau"]
        cl = ["N° médicament", "N° de lot", "Date de péremption", "Quantité", "Prix d'achat", "Grossiste"]
        cf = ["Code", "Raison sociale", "Téléphone", "Reste dû"]
        cc = ["Code client", "Nom", "Prénom", "Téléphone", "N° assuré", "Crédit"]
    else:
        t = {"p": "tblProduits", "l": "tblStock", "f": "tblFournisseurs", "c": "tblClients"}
        cp = ["IdProduit", "Libelle", "CodeBarre", "NumEnr", "PrixVente", "PrixAchat", "Liste"]
        cl = ["IdProduit", "NumLot", "Peremption", "Qte", "PrixAchat", "CodeFrs"]
        cf = ["CodeFrs", "Nom", "Tel", "Solde"]
        cc = ["IdClient", "Nom", "Prenom", "Tel", "NumAssure", "Solde"]
    texte, monnaie, date_, entier = "TEXT(255)", "CURRENCY", "DATETIME", "INTEGER"
    s = [f"CREATE TABLE {br(t['p'])} ({br(cp[0])} TEXT(10) PRIMARY KEY, {br(cp[1])} {texte}, {br(cp[2])} TEXT(13), {br(cp[3])} TEXT(30), {br(cp[4])} {monnaie}, {br(cp[5])} {monnaie}, {br(cp[6])} TEXT(20))",
         f"CREATE TABLE {br(t['l'])} ({br(cl[0])} TEXT(10), {br(cl[1])} TEXT(30), {br(cl[2])} {date_}, {br(cl[3])} {entier}, {br(cl[4])} {monnaie}, {br(cl[5])} TEXT(10))",
         f"CREATE TABLE {br(t['f'])} ({br(cf[0])} TEXT(10) PRIMARY KEY, {br(cf[1])} {texte}, {br(cf[2])} TEXT(20), {br(cf[3])} {monnaie})",
         f"CREATE TABLE {br(t['c'])} ({br(cc[0])} TEXT(10) PRIMARY KEY, {br(cc[1])} TEXT(100), {br(cc[2])} TEXT(100), {br(cc[3])} TEXT(20), {br(cc[4])} TEXT(20), {br(cc[5])} {monnaie})"]
    adate = lambda v: f"#{v.month:02d}/{v.day:02d}/{v.year}#"
    for p in d["produits"]:
        s.append(f"INSERT INTO {br(t['p'])} VALUES ({q(p['ref'])}, {q(p['nom'])}, {q(p['ean'])}, {q(p['amm'])}, {p['pv']}, {p['pa']}, {q('Psychotrope' if p['classe'] else '')})")
    for l in d["lots"]:
        s.append(f"INSERT INTO {br(t['l'])} VALUES ({q(l['ref_produit'])}, {q(l['lot'])}, {adate(l['peremption'])}, {l['qte']}, {l['pa']}, {q(l['frs'])})")
    for f in d["fournisseurs"]:
        s.append(f"INSERT INTO {br(t['f'])} VALUES ({q(f['ref'])}, {q(f['nom'])}, {q(f['tel'])}, {f['solde']})")
    for c in d["clients"]:
        s.append(f"INSERT INTO {br(t['c'])} VALUES ({q(c['ref'])}, {q(c['nom'])}, {q(c['prenom'])}, {q(c['tel'])}, {q(c['assure'])}, {c['credit']})")
    return "\n".join(s) + "\n"


# ---- SQLite, avec anomalies ---------------------------------------------------------------------------
def base_sqlite(d, chemin):
    """Copie des données avec des anomalies voulues (le chargement doit être bloqué ou les signaler). Rend la liste des anomalies."""
    a = json.loads(json.dumps(d, default=str))
    anomalies = []
    a["produits"][3]["ean"] = a["produits"][4]["ean"] = "6130000000017"; anomalies.append("même code-barres sur deux produits (P00004, P00005)")
    a["produits"][7]["ean"] = "6131234567890"; anomalies.append("code-barres à clé fausse (P00008)")
    a["produits"][9]["nom"] = ""; anomalies.append("produit sans désignation (P00010)")
    a["lots"][0]["qte"] = -5; anomalies.append("quantité négative (premier lot)")
    a["lots"][1]["peremption"] = "31/02/2027"; anomalies.append("date de péremption impossible (31/02/2027, deuxième lot)")
    a["lots"].append({"ref_produit": "P99999", "lot": "LORPHELIN", "peremption": "2027-06-30", "qte": 10, "frs": "F001", "pa": 100.0})
    anomalies.append("lot d'un produit inexistant (P99999)")
    a["clients"][2]["ref"] = a["clients"][1]["ref"]; anomalies.append(f"deux clients avec le même code ({a['clients'][1]['ref']})")
    if os.path.exists(chemin):
        os.remove(chemin)
    cx = sqlite3.connect(chemin)
    cx.executescript("""
        CREATE TABLE article (codeart TEXT, designation TEXT, gencod TEXT, prix_public REAL, pamp REAL, psycho INTEGER);
        CREATE TABLE lots (codeart TEXT, nolot TEXT, dpe TEXT, qt INTEGER, pamp REAL, codefrs TEXT);
        CREATE TABLE fourn (codefrs TEXT, societe TEXT, gsm TEXT, reste REAL);
        CREATE TABLE client (numcli TEXT, nom TEXT, prenom TEXT, gsm TEXT, carte TEXT, credit REAL);""")
    cx.executemany("INSERT INTO article VALUES (?,?,?,?,?,?)", [(p["ref"], p["nom"], p["ean"], p["pv"], p["pa"], 1 if p["classe"] else 0) for p in a["produits"]])
    cx.executemany("INSERT INTO lots VALUES (?,?,?,?,?,?)", [(l["ref_produit"], l["lot"], str(l["peremption"]), l["qte"], l["pa"], l["frs"]) for l in a["lots"]])
    cx.executemany("INSERT INTO fourn VALUES (?,?,?,?)", [(f["ref"], f["nom"], f["tel"], f["solde"]) for f in a["fournisseurs"]])
    cx.executemany("INSERT INTO client VALUES (?,?,?,?,?,?)", [(c["ref"], c["nom"], c["prenom"], c["tel"], c["assure"], c["credit"]) for c in a["clients"]])
    cx.commit(); cx.close()
    return anomalies


# ---- SQLite aux noms abrégés, puis illisibles (mêmes données, sans anomalie) ------------------------------
def bases_noms(d, dossier):
    structures = {
        "abrege.db": [("prd", ["prd_cod", "prd_des", "prd_cb", "prd_pv", "prd_pa"]),
                      ("stk", ["stk_prd", "stk_lot", "stk_dpe", "stk_qt", "stk_fou", "stk_pa"]),
                      ("fou", ["fou_cod", "fou_rsoc", "fou_tl", "fou_sld"]),
                      ("cli", ["cli_cod", "cli_nom", "cli_pnm", "cli_tl", "cli_nss", "cli_crd"])],
        # Lots : première colonne = n° de ligne, comme beaucoup de bases
        "illisible.db": [("T1", ["C1", "C2", "C3", "C4", "C5"]), ("T2", ["C0", "C1", "C2", "C3", "C4", "C5", "C6"]),
                         ("T3", ["C1", "C2", "C3", "C4"]), ("T4", ["C1", "C2", "C3", "C4", "C5", "C6"])]}
    lignes = [
        [(p["ref"], p["nom"], p["ean"], p["pv"], p["pa"]) for p in d["produits"]],
        [(l["ref_produit"], l["lot"], str(l["peremption"]), l["qte"], l["frs"], l["pa"]) for l in d["lots"]],
        [(f["ref"], f["nom"], f["tel"], f["solde"]) for f in d["fournisseurs"]],
        [(c["ref"], c["nom"], c["prenom"], c["tel"], c["assure"], c["credit"]) for c in d["clients"]]]
    for fichier, tables in structures.items():
        chemin = os.path.join(dossier, fichier)
        if os.path.exists(chemin):
            os.remove(chemin)
        cx = sqlite3.connect(chemin)
        for (table, colonnes), donnees in zip(tables, lignes):
            if len(colonnes) == len(donnees[0]) + 1:
                donnees = [(i,) + l for i, l in enumerate(donnees, 1)]
            cx.execute(f"CREATE TABLE {table} ({', '.join(colonnes)})")
            cx.executemany(f"INSERT INTO {table} VALUES ({', '.join('?' * len(colonnes))})", donnees)
        cx.commit(); cx.close()


# ---- CSV (ANSI, « ; », virgule décimale, dates jj/mm/aaaa) ------------------------------------------------
def fichiers_csv(d, dossier):
    os.makedirs(dossier, exist_ok=True)
    num = lambda v: f"{v:.2f}".replace(".", ",")
    jma = lambda v: v.strftime("%d/%m/%Y")
    def ecrire(nom, entete, lignes):
        with open(os.path.join(dossier, nom), "w", encoding="cp1252", newline="") as f:
            f.write(";".join(entete) + "\r\n")
            for l in lignes:
                f.write(";".join("" if v is None else str(v) for v in l) + "\r\n")
    ecrire("PRODUITS.csv", ["Code", "Désignation", "Code barre", "PPA", "Prix achat", "Liste"],
           [[p["ref"], p["nom"], p["ean"], num(p["pv"]), num(p["pa"]), "Psychotrope" if p["classe"] else ""] for p in d["produits"]])
    ecrire("STOCK.csv", ["Code produit", "Lot", "Péremption", "Quantité", "Prix achat", "Fournisseur"],
           [[l["ref_produit"], l["lot"], jma(l["peremption"]), l["qte"], num(l["pa"]), l["frs"]] for l in d["lots"]])
    ecrire("FOURNISSEURS.csv", ["Code", "Raison sociale", "Téléphone", "Solde"], [[f["ref"], f["nom"], f["tel"], num(f["solde"])] for f in d["fournisseurs"]])
    ecrire("CLIENTS.csv", ["Code", "Nom", "Prénom", "Téléphone", "N° assuré", "Crédit"],
           [[c["ref"], c["nom"], c["prenom"], c["tel"], c["assure"], num(c["credit"])] for c in d["clients"]])


# ---- Excel .xlsx (écrit à la main : aucun module à installer) ----------------------------------------------
def classeur_xlsx(d, chemin):
    feuilles = {
        "Produits": (["Référence", "Libellé", "EAN13", "Prix vente", "Prix achat"], [[p["ref"], p["nom"], p["ean"], p["pv"], p["pa"]] for p in d["produits"]]),
        "Lots": (["Référence", "N° lot", "Date péremption", "Quantité", "Prix achat"], [[l["ref_produit"], l["lot"], l["peremption"].strftime("%d/%m/%Y"), l["qte"], l["pa"]] for l in d["lots"]]),
        "Grossistes": (["Code", "Raison sociale", "Tél", "Dette"], [[f["ref"], f["nom"], f["tel"], f["solde"]] for f in d["fournisseurs"]]),
        "Clients": (["N° client", "Nom", "Prénom", "Mobile", "N° assuré", "Crédit"], [[c["ref"], c["nom"], c["prenom"], c["tel"], c["assure"], c["credit"]] for c in d["clients"]])}
    def col(i):
        s = ""
        i += 1
        while i:
            i, r = divmod(i - 1, 26); s = chr(65 + r) + s
        return s
    def cellule(r, c, v):
        ref = f"{col(c)}{r}"
        if isinstance(v, (int, float)):
            return f'<c r="{ref}"><v>{v}</v></c>'
        return f'<c r="{ref}" t="inlineStr"><is><t>{escape(str(v))}</t></is></c>'
    with zipfile.ZipFile(chemin, "w", zipfile.ZIP_DEFLATED) as z:
        noms = list(feuilles)
        z.writestr("[Content_Types].xml", '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
                   '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/>'
                   '<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>'
                   + "".join(f'<Override PartName="/xl/worksheets/sheet{i}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>' for i in range(1, len(noms) + 1))
                   + "</Types>")
        z.writestr("_rels/.rels", '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
                   '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>')
        z.writestr("xl/workbook.xml", '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" '
                   'xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>'
                   + "".join(f'<sheet name="{escape(n)}" sheetId="{i}" r:id="rId{i}"/>' for i, n in enumerate(noms, 1)) + "</sheets></workbook>")
        z.writestr("xl/_rels/workbook.xml.rels", '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
                   + "".join(f'<Relationship Id="rId{i}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i}.xml"/>' for i in range(1, len(noms) + 1))
                   + "</Relationships>")
        for i, n in enumerate(noms, 1):
            entete, lignes = feuilles[n]
            rangs = [entete] + lignes
            xml = "".join(f'<row r="{r}">' + "".join(cellule(r, c, v) for c, v in enumerate(l) if v not in (None, "")) + "</row>" for r, l in enumerate(rangs, 1))
            z.writestr(f"xl/worksheets/sheet{i}.xml", '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
                       f"<sheetData>{xml}</sheetData></worksheet>")


# ---- dBase III ------------------------------------------------------------------------------------------
def table_dbf(chemin, champs, lignes):
    """champs : (nom ≤ 10, type C/N/D, longueur, décimales)."""
    with open(chemin, "wb") as f:
        lg = 1 + sum(c[2] for c in champs)
        f.write(struct.pack("<BBBBIHH20x", 0x03, AUJOURDHUI.year - 1900, AUJOURDHUI.month, AUJOURDHUI.day, len(lignes), 32 + 32 * len(champs) + 1, lg))
        for nom, typ, lon, dec in champs:
            f.write(struct.pack("<11sc4xBB14x", nom.encode("ascii"), typ.encode("ascii"), lon, dec))
        f.write(b"\r")
        for l in lignes:
            f.write(b" ")
            for (nom, typ, lon, dec), v in zip(champs, l):
                if typ == "N":
                    s = (f"{v:.{dec}f}" if v is not None else "").rjust(lon)
                elif typ == "D":
                    s = v.strftime("%Y%m%d") if v else " " * 8
                else:
                    s = ("" if v is None else str(v))[:lon].ljust(lon)
                f.write(s.encode("cp850"))
        f.write(b"\x1a")


def fichiers_dbf(d, dossier):
    os.makedirs(dossier, exist_ok=True)
    table_dbf(os.path.join(dossier, "PRODUIT.DBF"), [("CODE", "C", 10, 0), ("LIBELLE", "C", 80, 0), ("CB", "C", 13, 0), ("PV", "N", 11, 2), ("PA", "N", 11, 2)],
              [[p["ref"], p["nom"], p["ean"], p["pv"], p["pa"]] for p in d["produits"]])
    table_dbf(os.path.join(dossier, "STOCK.DBF"), [("CODE", "C", 10, 0), ("NLOT", "C", 20, 0), ("DATEEXP", "D", 8, 0), ("QTE", "N", 6, 0), ("PA", "N", 11, 2)],
              [[l["ref_produit"], l["lot"], l["peremption"], l["qte"], l["pa"]] for l in d["lots"]])
    table_dbf(os.path.join(dossier, "FOURNIS.DBF"), [("CODEFRS", "C", 10, 0), ("RAISON", "C", 60, 0), ("TEL", "C", 15, 0), ("SOLDE", "N", 14, 2)],
              [[f["ref"], f["nom"], f["tel"], f["solde"]] for f in d["fournisseurs"]])
    table_dbf(os.path.join(dossier, "CLIENTS.DBF"), [("CODECLI", "C", 10, 0), ("NOM", "C", 40, 0), ("PRENOM", "C", 40, 0), ("TEL", "C", 15, 0), ("NSS", "C", 15, 0), ("CREDIT", "N", 14, 2)],
              [[c["ref"], c["nom"], c["prenom"], c["tel"], c["assure"], c["credit"]] for c in d["clients"]])


def main():
    if len(sys.argv) != 2:
        sys.exit("usage : python generer_bases_reprise.py <dossier de sortie>")
    racine = sys.argv[1]
    d = fabriquer()
    for sous in ("fichiers/sqlite", "fichiers/csv", "fichiers/excel", "fichiers/dbase", "sql"):
        os.makedirs(os.path.join(racine, sous), exist_ok=True)
    sqls = {"postgres_tiers.sql": sql_postgres(d), "sqlserver_gestpharma.sql": sql_sqlserver(d), "mariadb_officine.sql": sql_mariadb(d),
            "firebird_medic.sql": sql_firebird(d), "access_medicaments.sql": sql_access(d, "accdb"), "access_ancien.sql": sql_access(d, "mdb")}
    for nom, texte in sqls.items():
        with open(os.path.join(racine, "sql", nom), "w", encoding="utf-8", newline="\n") as f:
            f.write(texte)
    anomalies = base_sqlite(d, os.path.join(racine, "fichiers/sqlite/pharmasoft.db"))
    bases_noms(d, os.path.join(racine, "fichiers/sqlite"))
    fichiers_csv(d, os.path.join(racine, "fichiers/csv"))
    classeur_xlsx(d, os.path.join(racine, "fichiers/excel/export-officine.xlsx"))
    fichiers_dbf(d, os.path.join(racine, "fichiers/dbase"))
    t = totaux(d)
    lignes = ["# Totaux attendus après chaque reprise (vérification R-06)", "",
              "Mêmes données inventées dans toutes les bases, sauf SQLite (anomalies voulues, chargement à refuser ou à corriger).",
              "Les historiques Chifa n'existent que dans PostgreSQL (ventes_chifa) et SQL Server (T_FACT_CHIFA).", "",
              "| Total | Valeur |", "|---|---|"] + [f"| {k} | {v} |" for k, v in t.items()] + ["", "## Anomalies de la base SQLite", ""] + [f"- {a}" for a in anomalies]
    with open(os.path.join(racine, "attendus.md"), "w", encoding="utf-8") as f:
        f.write("\n".join(lignes) + "\n")
    print(json.dumps(t, ensure_ascii=False))


if __name__ == "__main__":
    main()
