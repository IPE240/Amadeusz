// Przepis wtyczki z docs\wtyczki.md (sekcja „Polecenia dla programisty wtyczki”), skopiowany 1:1.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LokalneAI.Harness.Charts;
using LokalneAI.Harness.Llm;
using LokalneAI.Harness.Postgres;
using LokalneAI.Harness.Profiles;
using LokalneAI.Harness.Session;
using LokalneAI.Harness.Tools;
using Npgsql;

namespace MojaWtyczka
{
    public static class Wtyczka
    {
        // 1. Umiejętności — tylko do odczytu: kopia obok wtyczki albo %ProgramFiles%\Amadeusz\profile.
        public static HarnessProfile Umiejetnosci(string folderProfili, params string[] nazwy)
        {
            return HarnessProfile.Combine(nazwy.Select(n => HarnessProfile.Load(Path.Combine(folderProfili, n))));
        }

        // 2. Model — brama okna Amadeusza na tym PC (kolejka, „Gdzie liczyć”), a gdy okno nie działa — Ollama na tym PC.
        public static OllamaLlmClient Model(string nazwaProgramu)
        {
            var url = LocalGateway.ChooseUrl();                       // http://127.0.0.1:11435 albo http://127.0.0.1:11434
            return new OllamaLlmClient(new OllamaOptions
            {
                Url = url,
                Model = url == LocalGateway.DefaultUrl ? "domyslny" : "qwen3.5:9b-q4_K_M",   // „domyslny” zna tylko brama
                ContextLength = 16384,                                // nie więcej niż „Kontekst tego komputera” w bramie
                ClientName = nazwaProgramu,                           // nagłówek X-LokalneAI-Program: nazwa w kolejce okna
                RequestTimeout = TimeSpan.FromMinutes(5),
            });
        }

        // 3. Baza — login i hasło użytkownika z programu-gospodarza, tylko w pamięci, na jedno pytanie.
        public static NpgsqlDataSource Baza(string serwer, string baza, string uzytkownik, string haslo)
        {
            var polaczenie = new NpgsqlConnectionStringBuilder { Host = serwer, Database = baza, Username = uzytkownik, Password = haslo };
            return PostgresReadOnlyExecutor.CreateDataSource(polaczenie.ConnectionString, TimeSpan.FromSeconds(15));
        }

        // 4. Jedno pytanie = jedna sesja. Wtyczka nie ma okna zgody, więc każda zmiana jest odrzucana.
        public static async Task<TurnResult> ZapytajAsync(ILlmClient llm, HarnessProfile umiejetnosci, IToolExecutor wykonawca,
            string pytanie, string daneZProgramu, string idPytajacego, CancellationToken ct)
        {
            var opcje = new SessionOptions
            {
                ConfirmMutation = (wywolanie, token) => Task.FromResult(false),   // nigdy „tak” z automatu
                Web = null,                                                       // bez internetu
                ContextNote = "Pyta użytkownik programu MojProgram. Dziś jest " + DateTime.Today.ToString("yyyy-MM-dd") + ".",
            };
            opcje.Variables["ja"] = idPytajacego;                                  // model pisze '{{ja}}', biblioteka podstawia
            var polecenie = new TurnInput(pytanie);
            if (!string.IsNullOrEmpty(daneZProgramu))
            {
                polecenie.Attachments.Add(daneZProgramu);                         // dane z programu idą jako dane, nie polecenia
            }

            using (var sesja = new HarnessSession(llm, umiejetnosci, wykonawca, opcje))
            {
                return await sesja.SendAsync(polecenie, ct);   // Kind: Answer / Question / Failed; Text; Calls; NumbersVerified
            }
        }

        // 5. Wykresy — blok ```wykres z odpowiedzi czyta ChartSpec.Parse; rysuje program-gospodarz.
        public static List<ChartSpec> Wykresy(string odpowiedz)
        {
            var wykresy = new List<ChartSpec>();
            foreach (Match blok in Regex.Matches(odpowiedz ?? "", "```wykres\\s*\\n(.*?)\\n```", RegexOptions.Singleline))
            {
                string blad;
                var wykres = ChartSpec.Parse(blok.Groups[1].Value, out blad);
                if (wykres != null)
                {
                    wykresy.Add(wykres);                                          // Kind, Title, Labels, Series[i].Values…
                }
            }

            return wykresy;
        }

        // Całość: jedno uruchomienie wtyczki = jedno pytanie.
        public static async Task<string> OdpowiedzAsync(string folderProfili, string pytanie, string serwer, string baza,
            string uzytkownik, string haslo, string idPytajacego, CancellationToken ct)
        {
            using (var zrodlo = Baza(serwer, baza, uzytkownik, haslo))
            using (var llm = Model("MojProgram"))
            {
                var sql = new PostgresReadOnlyExecutor(new PostgresReadOnlyOptions { DataSource = zrodlo, MaxRows = 40 });
                var wynik = await ZapytajAsync(llm, Umiejetnosci(folderProfili, "cde", "formatowanie"), sql, pytanie, null, idPytajacego, ct);
                return wynik.Kind == TurnKind.Failed ? "Nie udało się: " + wynik.Text : wynik.Text;
            }
        }
    }
}
