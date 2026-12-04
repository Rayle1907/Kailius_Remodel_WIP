using System;
using UnityEngine;

public static class ResearchPlayerState
{
    private const string PlayerIdKey = "research_player_id";
    private const string VariantKey = "research_offer_variant";
    private const string BalanceKey = "research_currency_balance";
    private const string TotalDeathsKey = "research_total_deaths";
    private const string OnboardingKey = "research_revive_onboarding_completed";
    private const string OnboardingRevisionKey = "research_revive_onboarding_revision";
    public const int CurrentReviveOnboardingRevision = 3;

    private const string PlaythroughKey = "research_playthrough_id";
    private const string OfferCountPrefix = "research_gauntlet_offers_v1_";
    private const string PurchaseCountPrefix = "research_gauntlet_revive_purchases_v1_";

    public static string PlaythroughId
    {
        get
        {
            if (!PlayerPrefs.HasKey(PlaythroughKey))
            {
                PlayerPrefs.SetString(PlaythroughKey, Guid.NewGuid().ToString("N"));
                PlayerPrefs.Save();
            }
            return PlayerPrefs.GetString(PlaythroughKey);
        }
    }

    public static int GetSegmentAttemptCount(string segmentId, string segmentVersion)
    {
        string key = GetAttemptCountKey(segmentId, segmentVersion);
        return Mathf.Max(0, PlayerPrefs.GetInt(key, 0));
    }

    public static int AdvanceSegmentAttemptCount(string segmentId, string segmentVersion)
    {
        int count = Math.Min(int.MaxValue - 1, GetSegmentAttemptCount(segmentId, segmentVersion)) + 1;
        PlayerPrefs.SetInt(GetAttemptCountKey(segmentId, segmentVersion), count);
        PlayerPrefs.Save();
        return count;
    }

    private static string GetAttemptCountKey(string segmentId, string segmentVersion)
    {
        return "research_attempt_v1_" + PlayerId + "_" + segmentId + "_" + segmentVersion;
    }

    public static int GetGauntletOfferCount(string gauntletId)
    {
        return Mathf.Max(0, PlayerPrefs.GetInt(GetGauntletOfferCountKey(gauntletId), 0));
    }

    private static string GetGauntletOfferCountKey(string gauntletId)
    {
        return OfferCountPrefix + PlaythroughId + "_" + gauntletId;
    }

    public static int GetGauntletRevivePurchaseCount(string gauntletId)
    {
        return Mathf.Max(0, PlayerPrefs.GetInt(GetGauntletRevivePurchaseCountKey(gauntletId), 0));
    }

    private static string GetGauntletRevivePurchaseCountKey(string gauntletId)
    {
        return PurchaseCountPrefix + PlaythroughId + "_" + gauntletId;
    }

    public static int AdvanceGauntletRevivePurchaseCount(string gauntletId)
    {
        int count = GetGauntletRevivePurchaseCount(gauntletId);
        if (count < int.MaxValue) count++;
        PlayerPrefs.SetInt(GetGauntletRevivePurchaseCountKey(gauntletId), count);
        PlayerPrefs.Save();
        return count;
    }

    public static bool ResetEmbersAndGauntletOfferCount(string gauntletId)
    {
        if (string.IsNullOrWhiteSpace(gauntletId))
        {
            return false;
        }

        PremiumCurrencyBalance = InitialPremiumCurrency;
        PlayerPrefs.SetInt(BalanceKey, InitialPremiumCurrency);
        PlayerPrefs.SetInt(GetGauntletOfferCountKey(gauntletId), 0);
        PlayerPrefs.SetInt(GetGauntletRevivePurchaseCountKey(gauntletId), 0);
        PlayerPrefs.Save();
        PremiumCurrencyBalanceChanged?.Invoke(PremiumCurrencyBalance);
        return true;
    }

    public static int AdvanceGauntletOfferCount(string gauntletId)
    {
        int count = GetGauntletOfferCount(gauntletId);
        if (count < int.MaxValue) count++;
        PlayerPrefs.SetInt(GetGauntletOfferCountKey(gauntletId), count);
        PlayerPrefs.Save();
        return count;
    }

    public static void ResetGauntletOfferCounts()
    {
        PlayerPrefs.SetString(PlaythroughKey, Guid.NewGuid().ToString("N"));
        PlayerPrefs.Save();
    }

    public const int InitialPremiumCurrency = 100;
    public const string PremiumCurrencyDisplayName = "Embers";

    public static event Action<int> PremiumCurrencyBalanceChanged;

    public static string PlayerId { get; private set; }
    public static string OfferVariant { get; private set; }
    public static int PremiumCurrencyBalance { get; private set; }
    public static bool ReviveOnboardingCompleted => PlayerPrefs.GetInt(OnboardingRevisionKey,
        PlayerPrefs.GetInt(OnboardingKey, 0) == 1 ? 1 : 0) >= CurrentReviveOnboardingRevision;

    public static void MarkReviveOnboardingCompleted()
    {
        if (ReviveOnboardingCompleted) return;
        PlayerPrefs.SetInt(OnboardingRevisionKey, CurrentReviveOnboardingRevision);
        PlayerPrefs.Save();
    }

    public static void ResetReviveOnboarding()
    {
        PlayerPrefs.DeleteKey(OnboardingKey);
        PlayerPrefs.DeleteKey(OnboardingRevisionKey);
        PlayerPrefs.Save();
    }

    public static void EnsureInitialized()
    {
        if (!PlayerPrefs.HasKey(PlayerIdKey))
        {
            PlayerPrefs.SetString(PlayerIdKey, Guid.NewGuid().ToString("N"));
        }

        if (!PlayerPrefs.HasKey(VariantKey))
        {
            PlayerPrefs.SetString(VariantKey, UnityEngine.Random.value < 0.5f ? "A" : "B");
        }

        if (!PlayerPrefs.HasKey(BalanceKey))
        {
            PlayerPrefs.SetInt(BalanceKey, InitialPremiumCurrency);
        }

        if (!PlayerPrefs.HasKey(TotalDeathsKey))
        {
            PlayerPrefs.SetInt(TotalDeathsKey, 0);
        }

        PlayerPrefs.Save();

        PlayerId = PlayerPrefs.GetString(PlayerIdKey);
        OfferVariant = PlayerPrefs.GetString(VariantKey);
        PremiumCurrencyBalance = PlayerPrefs.GetInt(BalanceKey, InitialPremiumCurrency);
    }

    public static int TotalDeaths => PlayerPrefs.GetInt(TotalDeathsKey, 0);

    public static int IncrementTotalDeaths()
    {
        int total = TotalDeaths + 1;
        PlayerPrefs.SetInt(TotalDeathsKey, total);
        PlayerPrefs.Save();
        return total;
    }

    public static bool TrySpendPremiumCurrency(int amount)
    {
        if (amount < 0 || PremiumCurrencyBalance < amount)
        {
            return false;
        }

        PremiumCurrencyBalance -= amount;
        PlayerPrefs.SetInt(BalanceKey, PremiumCurrencyBalance);
        PlayerPrefs.Save();
        PremiumCurrencyBalanceChanged?.Invoke(PremiumCurrencyBalance);
        return true;
    }
}
