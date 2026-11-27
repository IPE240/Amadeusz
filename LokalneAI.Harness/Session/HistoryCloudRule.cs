using System;
using System.Collections.Generic;
using System.Linq;
using LokalneAI.Harness.Llm;

namespace LokalneAI.Harness.Session
{
    /// <summary>
    /// Zasada chmury dla historii rozmowy (audyt 2026-11-27): dane, które umiejętność wolno wysłać tylko do części dostawców
    /// (pole <c>chmura</c> w <c>profil.json</c>, np. <c>cde</c> — modele lokalne i Claude), zostają w rozmowie także po odznaczeniu
    /// umiejętności albo zmianie modelu. Rozmowa pamięta więc najostrzejszą zasadę dotąd: część wspólną pól <c>chmura</c> umiejętności,
    /// które w niej działały (także u podagentów), zawężoną do <see cref="PrivateDataProviders"/>, gdy czytano dane samego programu.
    /// Zasada to lista id dostawców (<c>anthropic</c>, <c>openai</c>, <c>google</c>); pusta lista = tylko modele lokalne,
    /// null = bez ograniczeń. Sprawdza ją <see cref="HarnessSession"/> (<see cref="SessionOptions.HistoryCloudProviders"/>).
    /// </summary>
    public static class HistoryCloudRule
    {
        /// <summary>
        /// Dostawcy, którym wolno dać dane samego Amadeusza (ustawienia, dzienniki, rozmowy): Claude (decyzja użytkownika z 2026-11-19);
        /// ta sama lista co dla strażnika (<see cref="Tools.SafetyOptions.PrivateFolders"/>).
        /// </summary>
        public static IReadOnlyList<string> PrivateDataProviders { get; } = Tools.SafetyRules.TrustedCloudsForPrivateData.OrderBy(p => p, StringComparer.Ordinal).ToList();

        /// <summary>
        /// Część wspólna zasady <paramref name="rule"/> i listy <paramref name="allowed"/> (null w obu = bez ograniczeń). Id bez
        /// spacji, małymi literami, bez powtórzeń.
        /// </summary>
        public static IReadOnlyList<string> Restrict(IEnumerable<string> rule, IEnumerable<string> allowed)
        {
            if (allowed == null)
            {
                return rule == null ? null : Normalize(rule);
            }

            var limit = Normalize(allowed);
            return rule == null ? limit : Normalize(rule).Where(limit.Contains).ToList();
        }

        /// <summary>
        /// Czy historię z zasadą <paramref name="rule"/> wolno wysłać modelowi liczonemu przez <paramref name="cloudProviderId"/>
        /// (null = model lokalny albo sieć biura — zawsze wolno; dostawca spoza <see cref="CloudProvider.All"/> — nigdy przy zasadzie).
        /// </summary>
        public static bool Allows(IEnumerable<string> rule, string cloudProviderId)
        {
            if (string.IsNullOrWhiteSpace(cloudProviderId) || rule == null)
            {
                return true;
            }

            var id = cloudProviderId.Trim().ToLowerInvariant();
            return CloudProvider.Find(id) != null && Normalize(rule).Contains(id);
        }

        /// <summary>Opis zasady dla człowieka: „modele lokalne i Claude (Anthropic)”, „tylko modele lokalne”; null — „bez ograniczeń”.</summary>
        public static string Describe(IEnumerable<string> rule)
            => rule == null ? "bez ograniczeń" : CloudProvider.DescribeAllowed(rule);

        /// <summary>
        /// Odmowa, gdy historii z zasadą <paramref name="rule"/> nie wolno wysłać modelowi <paramref name="modelName"/> liczonemu przez
        /// <paramref name="cloudProviderId"/>: zdanie po polsku z propozycją nowej rozmowy. Null = wolno.
        /// </summary>
        public static string Refusal(IEnumerable<string> rule, string cloudProviderId, string modelName)
        {
            if (Allows(rule, cloudProviderId))
            {
                return null;
            }

            var provider = CloudProvider.Find(cloudProviderId);
            var who = provider != null ? provider.Family + " (" + provider.Name + ")" : "serwer w internecie spoza listy dozwolonych";
            return "Ta rozmowa ma w historii dane umiejętności, które wolno wysłać tylko tak: " + Describe(rule)
                + ". Model " + (string.IsNullOrWhiteSpace(modelName) ? "" : modelName + " ") + "to " + who
                + ", więc nie dostanie tej rozmowy (odznaczenie umiejętności tego nie zmienia — jej wyniki zostały w historii). "
                + "Kliknij „Nowa rozmowa”, żeby zacząć bez tych danych, albo wybierz dozwolony model.";
        }

        private static List<string> Normalize(IEnumerable<string> ids)
            => ids.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
    }
}
