using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Storage;

namespace OpenSekai.App.Library
{
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class CoinPurchase
    {
        [JsonProperty("id", Required = Required.Always)]
        public string Id { get; }

        [JsonProperty("item", Required = Required.Always)]
        public string Item { get; }

        [JsonProperty("amount", Required = Required.Always)]
        public int Amount { get; }

        [JsonProperty("time", Required = Required.Always)]
        public DateTimeOffset Time { get; }

        [JsonConstructor]
        internal CoinPurchase(string id, string item, int amount, DateTimeOffset time)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(item) || amount <= 0 || time == default)
                throw new ArgumentException(L.T("无效的金币兑换记录。"));
            Id = id;
            Item = item;
            Amount = amount;
            Time = time.ToUniversalTime();
        }
    }

    [JsonObject(MemberSerialization.OptIn)]
    internal sealed class CoinSpending
    {
        [JsonProperty("transactions", Required = Required.Always)]
        private Dictionary<string, CoinPurchase> _transactions = new(StringComparer.Ordinal);

        /// <summary>
        /// The items bought, worked out from the purchases when first asked for and dropped whenever they
        /// change. Only a cache: the purchases are the record of what the player owns.
        /// </summary>
        private HashSet<string> _bought;

        internal int Count => _transactions.Count;
        internal long Total => _transactions.Values.Sum(row => (long)row.Amount);

        /// <summary>True once any purchase is of <paramref name="item"/>.</summary>
        internal bool Bought(string item) =>
            item != null && (_bought ??= new HashSet<string>(_transactions.Values.Select(row => row.Item), StringComparer.Ordinal)).Contains(item);

        internal IReadOnlyList<CoinPurchase> LatestFirst() => _transactions.Values.OrderByDescending(row => row.Time)
            .ThenBy(row => row.Id, StringComparer.Ordinal).ToArray();

        internal bool Contains(string id, string item, int amount)
        {
            if (!_transactions.TryGetValue(id, out var existing)) return false;
            if (existing.Item != item || existing.Amount != amount)
                throw new InvalidDataException(L.T("同一笔兑换的商品或金额不一致。"));
            return true;
        }

        internal CoinSpending With(CoinPurchase row)
        {
            var next = new CoinSpending { _transactions = new Dictionary<string, CoinPurchase>(_transactions, StringComparer.Ordinal) };
            next._transactions.Add(row.Id, row);
            return next;
        }

        internal CoinSpending Reconcile(long income, out long balance)
        {
            balance = income - Total;
            if (balance >= 0) return this;
            var next = new CoinSpending { _transactions = new Dictionary<string, CoinPurchase>(_transactions, StringComparer.Ordinal) };
            foreach (var row in LatestFirst())
            {
                next._transactions.Remove(row.Id);
                balance += row.Amount;
                if (balance >= 0) break;
            }
            return next;
        }

        // Called on the staged copy only. Reject conflicting receipts before the import can be activated.
        internal List<string> Merge(CoinSpending incoming)
        {
            var added = new List<string>();
            foreach (var row in incoming._transactions.Values)
                if (!Contains(row.Id, row.Item, row.Amount))
                {
                    _transactions.Add(row.Id, row);
                    added.Add(row.Id);
                }
            _bought = null;
            return added;
        }

        internal bool ContainsId(string id) => _transactions.ContainsKey(id);

        internal static CoinSpending Decode(string json)
        {
            var spending = ProfileBackupArchive.Parse(json).ToObject<CoinSpending>();
            if (spending._transactions.Any(pair => pair.Value == null || pair.Key != pair.Value.Id))
                throw new InvalidDataException(L.T("无效的金币兑换记录。"));
            return spending;
        }
    }

    public sealed partial class PlayerProfileStore
    {
        internal const string SPENDING_FILE = "coin-spending.json";
        private string SpendingPath => Path.Combine(_directory, SPENDING_FILE);
        private CoinSpending _spending;
        private CoinSpending Spending => _spending ??= LoadSpending();
        private CoinSpending LoadSpending() => File.Exists(SpendingPath)
            ? CoinSpending.Decode(File.ReadAllText(SpendingPath)) : new CoinSpending();

        internal const int DEBUG_COIN_GRANT = 10000;
        private string DebugCreditPath => Path.Combine(_root, "debug-coins.txt");
        private long? _debugCredit;
        private long DebugCredit => _debugCredit ??= File.Exists(DebugCreditPath)
            ? long.Parse(File.ReadAllText(DebugCreditPath), NumberStyles.None, CultureInfo.InvariantCulture) : 0L;

        public bool RedeemCoinCode(string code)
        {
            if (string.IsNullOrWhiteSpace(code) || ProfileDebugCodes.Digest(code) != ProfileDebugCodes.COINS) return false;
            GrantDebugCoins();
            return true;
        }

        private void GrantDebugCoins()
        {
            RequireIdle();
            ReadCoins();
            long credit = checked(DebugCredit + DEBUG_COIN_GRANT);
            AtomicFile.WriteAllText(DebugCreditPath, credit.ToString(CultureInfo.InvariantCulture));
            _debugCredit = credit;
            CancelPendingPreview();
        }

        public long RecalculateCoins()
        {
            RequireIdle();
            var claims = LoadClaims();
            var spending = LoadSpending();
            History.Reload();
            CancelPendingPreview();
            if (File.Exists(DebugCreditPath)) File.Delete(DebugCreditPath);
            _debugCredit = 0;
            _cachedClaims = claims;
            _spending = spending;
            return ReadCoins();
        }

        private long CoinIncome(RankingHistory history, AchievementClaims claims) =>
            checked(history.PlayCoins + claims.CoinRewards + DebugCredit);

        public long ReadCoins()
        {
            var spending = Spending;
            var next = spending.Reconcile(CoinIncome(History, ReadClaims()), out long balance);
            if (next != spending)
            {
                RequireIdle();
                // The purchases taken back first: the balance rests on them. Putting the default avatar,
                // stage and theme back follows, and a failed write there is retried on the next read
                // rather than failing the coins (X-E3).
                AtomicFile.WriteAllText(SpendingPath, JsonConvert.SerializeObject(next));
                _spending = next;
                _unownedGoodsPending = true;
                CancelPendingPreview();
            }
            if (_unownedGoodsPending && !_busy) DropUnownedGoods(next);
            return balance;
        }

        // Purchases were taken back and the goods they paid for may still be in use.
        private bool _unownedGoodsPending;

        private void DropUnownedGoods(CoinSpending spending)
        {
            try
            {
                var appearance = ReadAppearance();
                var adjusted = PurchasedAppearance(appearance, spending);
                if (appearance != adjusted)
                    AtomicFile.WriteAllText(ProfilePath, JsonConvert.SerializeObject(adjusted));
                ResetUnownedGoods(spending);
                _unownedGoodsPending = false;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                UnityEngine.Debug.LogWarning("[Profile] Could not put the default goods back yet: " + exception.Message);
            }
        }

        private static ProfileAppearance PurchasedAppearance(ProfileAppearance appearance, CoinSpending spending) =>
            ShopAvatars.Sells(appearance.AvatarId) && !spending.Bought(ShopAvatars.ItemId(appearance.AvatarId))
                ? new ProfileAppearance(appearance.Nickname, DEFAULT_AVATAR) : appearance;

        /// <summary>Puts the default stage and the default theme back where the one in use is no longer paid for.</summary>
        private void ResetUnownedGoods(CoinSpending spending)
        {
            var settings = _liveSettings?.Load();
            string stage = settings?.LiveBackgroundId;
            string theme = settings?.UiThemeId;
            bool dropStage = Sekai.LiveStages.Find(stage) != null && !spending.Bought(Sekai.LiveStages.ItemId(stage));
            // An id this version does not know is dropped too, so it is not read back on every start (R-I6).
            bool dropTheme = theme != null && (Sekai.UiThemes.Find(theme) == null || !spending.Bought(Sekai.UiThemes.ItemId(theme)));
            if (!dropStage && !dropTheme) return;
            if (dropStage) settings.LiveBackgroundId = null;
            if (dropTheme) settings.UiThemeId = null;
            if (_liveSettings.Save(settings)) return;
            settings.LiveBackgroundId = stage;
            settings.UiThemeId = theme;
            throw new IOException(L.T("无法保存默认背景和主题。"));
        }

        public IReadOnlyList<CoinPurchase> ReadPurchases() => ReadPurchases(out _);

        internal IReadOnlyList<CoinPurchase> ReadPurchases(out long balance, bool recalculate = false)
        {
            balance = recalculate ? RecalculateCoins() : ReadCoins();
            return Spending.LatestFirst();
        }

        /// <summary>Use the same transaction ID on retry. Returns false if the same purchase was already recorded.</summary>
        public bool SpendCoins(string transactionId, string item, int amount)
        {
            RequireIdle();
            var row = new CoinPurchase(transactionId, item, amount, DateTimeOffset.UtcNow);
            long balance = ReadCoins();
            if (Spending.Contains(row.Id, row.Item, row.Amount)) return false;
            if (balance < amount) throw new InvalidOperationException(L.T("金币余额不足。"));
            var next = Spending.With(row);
            AtomicFile.WriteAllText(SpendingPath, JsonConvert.SerializeObject(next));
            _spending = next;
            CancelPendingPreview();
            return true;
        }
    }
}
