using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

#nullable enable

namespace StackerUI
{
    public sealed class StackingEngine
    {
        private readonly Config cfg;

        // Stable orderId ÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¾Ãƒâ€šÃ‚Â¢ live order
        private readonly Dictionary<string, Order> ordersByOrderId = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> lastSeenByOrderId = new(StringComparer.OrdinalIgnoreCase);

        // Scheduled queue: will enter stacking at promoteAt
        private readonly Dictionary<string, (Order order, DateTime promoteAtUtc)> scheduled = new(StringComparer.OrdinalIgnoreCase);

        public readonly List<Stack> Stacks = new();
        public event Action? Changed;

        private readonly Regex postcodeRegex = new(@"\b(\d{4})\s?[A-Za-z]{2}\b", RegexOptions.Compiled);

        private string ExportsDir => Path.Combine(AppContext.BaseDirectory, "exports");

        public StackingEngine(Config cfg)
        {
            this.cfg = cfg;
            Directory.CreateDirectory(ExportsDir);
        }

        // ---- public API ----

        public void Ingest(IEnumerable<DeliveryRaw> rawList)
        {
            var now = DateTime.UtcNow;
            var graceSeconds = cfg.stacking.disappearance_grace_seconds;
            var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var raw in rawList)
            {
                if (!IsWanted(raw)) continue;
                NormalizeRaw(raw);

                if (!ordersByOrderId.TryGetValue(raw.orderId, out var order))
                {
                    order = new Order
                    {
                        OrderId = raw.orderId,
                        Uuid = raw.uuid,
                        Restaurant = raw.restaurantName,
                        Address = raw.addressLine,
                        Postcode = raw.postcode,
                        City = raw.city,
                        Status = raw.status,
                        IsDelivery = string.Equals(raw.type, "delivery", StringComparison.OrdinalIgnoreCase),
                        RequestedAsap = raw.requestedAsap,
                        FirstSeenUtc = now,
                        ConfirmedTimeUtc = raw.confirmedTime?.ToUniversalTime(),
                        PromisedDoorTimeUtc = raw.confirmedTime?.ToUniversalTime(),
                        DueByUtc = raw.confirmedTime?.ToUniversalTime()
                    };

                    order.Corridor = ComputeCorridor(order.Postcode);
                    ComputePromoteAt(order);

                    ordersByOrderId[order.OrderId] = order;

                    if (order.PromoteAtUtc.HasValue && order.PromoteAtUtc.Value > now)
                    {
                        scheduled[order.OrderId] = (order, order.PromoteAtUtc.Value);
                    }
                    else
                    {
                        TryPlaceIntoStacks(order);
                    }
                }
                else
                {
                    // Update to avoid duplication on reassignment
                    if (!string.IsNullOrWhiteSpace(raw.status))
                        order.Status = raw.status;

                    if (!string.IsNullOrWhiteSpace(raw.restaurantName))
                        order.Restaurant = raw.restaurantName;

                    if (!string.IsNullOrWhiteSpace(raw.addressLine))
                        order.Address = raw.addressLine;

                    if (!string.IsNullOrWhiteSpace(raw.postcode))
                        order.Postcode = raw.postcode;

                    if (!string.IsNullOrWhiteSpace(raw.city))
                        order.City = raw.city;

                    order.RequestedAsap = raw.requestedAsap;

                    var prevPromote = order.PromoteAtUtc;
                    order.ConfirmedTimeUtc = raw.confirmedTime?.ToUniversalTime();
                    order.PromisedDoorTimeUtc = order.ConfirmedTimeUtc;
                    order.DueByUtc = order.ConfirmedTimeUtc;

                    var newCorridor = ComputeCorridor(order.Postcode);
                    if (!string.Equals(newCorridor, order.Corridor, StringComparison.Ordinal))
                        order.Corridor = newCorridor;

                    if (order.StackId == null)
                    {
                        ComputePromoteAt(order);
                        if (order.PromoteAtUtc.HasValue && order.PromoteAtUtc.Value > now)
                        {
                            scheduled[order.OrderId] = (order, order.PromoteAtUtc.Value);
                        }
                        else
                        {
                            scheduled.Remove(order.OrderId);
                            TryPlaceIntoStacks(order);
                        }
                    }
                }

                lastSeenByOrderId[raw.orderId] = now;
                activeIds.Add(raw.orderId);
            }

            // Drop disappeared orders after grace
            var toRemove = new List<string>();
            foreach (var kvp in lastSeenByOrderId)
            {
                if (activeIds.Contains(kvp.Key)) continue;
                if ((now - kvp.Value).TotalSeconds > graceSeconds)
                    toRemove.Add(kvp.Key);
            }
            foreach (var id in toRemove)
            {
                scheduled.Remove(id);

                if (ordersByOrderId.TryGetValue(id, out var o) && o.StackId != null)
                {
                    var st = Stacks.FirstOrDefault(s => s.Id == o.StackId);
                    if (st != null && !st.IsLocked)
                    {
                        st.Orders.RemoveAll(x => x.OrderId.Equals(id, StringComparison.OrdinalIgnoreCase));
                        if (st.Orders.Count == 0)
                        {
                            st.IsLocked = true;
                            st.ClosedUtc = now;
                        }
                    }
                }
                ordersByOrderId.Remove(id);
                lastSeenByOrderId.Remove(id);
            }

            PromoteDue(now);
            ApplyFormingWindows(now);

            Changed?.Invoke();
        }

        public IReadOnlyList<ScheduledDisplay> GetScheduledForUi()
        {
            return scheduled.Values
                .OrderBy(x => x.promoteAtUtc)
                .Select(x => new ScheduledDisplay(x.order, x.promoteAtUtc))
                .ToList();
        }

        public IReadOnlyList<Stack> GetActiveStacks() => Stacks.OrderBy(s => s.OpenedUtc).ToList();

        public IReadOnlyList<StackDisplay> GetActiveStacksForUi()
        {
            var now = DateTime.UtcNow;
            var openStacks = Stacks.Where(s => !s.IsLocked).ToList();
            var activeCorridors = openStacks.Select(s => s.Corridor).Distinct(StringComparer.Ordinal).ToList();
            var useCap = activeCorridors.Count > 1;
            var formingWindow = TimeSpan.FromMinutes(cfg.stacking.forming_window_minutes);
            var capWindow = TimeSpan.FromMinutes(cfg.stacking.oldest_cap_minutes_when_multi);

            TimeSpan? RemainingFor(Stack stack)
            {
                if (stack.IsLocked) return null;
                var limit = useCap ? capWindow : formingWindow;
                var remaining = limit - (now - stack.OpenedUtc);
                return remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
            }

            return Stacks
                .OrderBy(s => s.IsLocked)
                .ThenByDescending(s => s.OpenedUtc)
                .Select(s => new StackDisplay(s, RemainingFor(s)))
                .ToList();
        }

        public bool ForceLock(string stackId, string? driverId, string reason)
        {
            var st = Stacks.FirstOrDefault(s => s.Id == stackId);
            if (st == null || st.IsLocked) return false;
            st.DriverId = driverId;
            LockStack(st, reason);
            return true;
        }

        // ---- internals ----

        private static bool IsWanted(DeliveryRaw r)
        {
            if (!string.Equals(r.type, "delivery", StringComparison.OrdinalIgnoreCase)) return false;
            var status = (r.status ?? "").ToLowerInvariant();
            if (status.Contains("cancelled") || status.Contains("canceled")) return false;
            if (status.Contains("completed")) return false;
            return true;
        }

        private void NormalizeRaw(DeliveryRaw r)
        {
            if (string.IsNullOrWhiteSpace(r.postcode))
            {
                r.postcode = string.Empty;
            }
            else
            {
                r.postcode = r.postcode.Trim().ToUpperInvariant().Replace("  ", " ");
            }
        }

        private string ComputeCorridor(string? postcode)
        {
            if (string.IsNullOrWhiteSpace(postcode))
                return "UNKNOWN";

            var normalized = postcode.Trim().ToUpperInvariant();
            var m = postcodeRegex.Match(normalized);
            if (!m.Success) return "UNKNOWN";
            var prefix4 = m.Groups[1].Value;

            if (cfg.stacking.center_postcodes.Any(c => string.Equals(c, prefix4, StringComparison.Ordinal)))
                return "CENTER";

            return prefix4;
        }

        private void ComputePromoteAt(Order o)
        {
            if (o.RequestedAsap)
            {
                o.PromoteAtUtc = null;
                return;
            }

            var pad = TimeSpan.FromMinutes(cfg.stacking.prep_minutes + cfg.stacking.delivery_minutes);
            var baseConfirmed = o.ConfirmedTimeUtc;

            if (baseConfirmed is null)
            {
                var baseTime = o.PromisedDoorTimeUtc ?? o.DueByUtc ?? o.FirstSeenUtc;
                o.PromoteAtUtc = baseTime - pad;
                return;
            }

            o.PromoteAtUtc = baseConfirmed.Value - pad;
        }

        private void PromoteDue(DateTime nowUtc)
        {
            var due = scheduled.Values
                .Where(x => x.promoteAtUtc <= nowUtc)
                .Select(x => x.order.OrderId)
                .ToList();

            foreach (var id in due)
            {
                if (scheduled.TryGetValue(id, out var entry))
                {
                    scheduled.Remove(id);
                    TryPlaceIntoStacks(entry.order);
                }
            }
        }

        private void TryPlaceIntoStacks(Order o)
        {
            if (o.StackId != null) return;

            var corridor = o.Corridor;

            var candidate = Stacks
                .Where(s => !s.IsLocked && (s.Corridor == corridor || s.Corridor == "CENTER" || corridor == "CENTER"))
                .OrderBy(s => s.OpenedUtc)
                .FirstOrDefault(s => s.Size < cfg.stacking.max_stack_size);

            if (candidate == null)
            {
                candidate = new Stack
                {
                    Corridor = corridor,
                    OpenedUtc = DateTime.UtcNow
                };
                Stacks.Add(candidate);
            }

            candidate.Orders.Add(o);
            o.StackId = candidate.Id;

            if (candidate.Size >= cfg.stacking.max_stack_size)
                LockStack(candidate, "max-size");
        }

        private void ApplyFormingWindows(DateTime nowUtc)
        {
            var openStacks = Stacks.Where(s => !s.IsLocked).ToList();
            if (openStacks.Count == 0) return;

            var activeCorridors = openStacks.Select(s => s.Corridor).Distinct(StringComparer.Ordinal).ToList();
            var formingWindow = TimeSpan.FromMinutes(cfg.stacking.forming_window_minutes);
            var capWindow = TimeSpan.FromMinutes(cfg.stacking.oldest_cap_minutes_when_multi);
            var useCap = activeCorridors.Count > 1;

            foreach (var s in openStacks)
            {
                var age = nowUtc - s.OpenedUtc;
                var limit = useCap ? capWindow : formingWindow;
                if (age >= limit)
                    LockStack(s, useCap ? "oldest-cap" : "forming-window");
            }
        }

        private void LockStack(Stack st, string reason)
        {
            if (st.IsLocked) return;
            st.IsLocked = true;
            st.LockReason = reason;
            st.ClosedUtc = DateTime.UtcNow;

            foreach (var o in st.Orders)
            {
                o.IsLocked = true;
                o.LockReason = reason;
                o.DriverId ??= st.DriverId;
            }

            ExportOnLock(st);
        }

        // ---- exports ----

        private void ExportOnLock(Stack st)
        {
            var date = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var stacksCsv = Path.Combine(ExportsDir, $"stacks_{date}.csv");
            var ordersCsv = Path.Combine(ExportsDir, $"orders_{date}.csv");

            var stackHeader = "stack_id,corridor,opened_utc,closed_utc,size,order_ids,postcodes,driver_id,reason";
            var orderHeader = "order_id,restaurant,created_at_utc,stack_id,corridor,postcode,address,driver_id,reason";

            AppendCsv(stacksCsv, stackHeader, FormatStackRow(st));
            foreach (var o in st.Orders)
                AppendCsv(ordersCsv, orderHeader, FormatOrderRow(o, st));
        }

        private static void AppendCsv(string path, string header, string row)
        {
            var createHeader = !File.Exists(path);
            using var sw = new StreamWriter(path, append: true, Encoding.UTF8);
            if (createHeader) sw.WriteLine(header);
            sw.WriteLine(row);
        }

        private static string CsvEscape(string? s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Contains(',') || s.Contains('"') || s.Contains('\n'))
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        private static string FormatStackRow(Stack st)
        {
            var orderIds = string.Join('|', st.Orders.Select(o => o.OrderId));
            var postcodes = string.Join('|', st.Orders.Select(o => o.Postcode));
            return string.Join(',',
                CsvEscape(st.Id),
                CsvEscape(st.Corridor),
                CsvEscape(st.OpenedUtc.ToString("o")),
                CsvEscape(st.ClosedUtc?.ToString("o") ?? ""),
                st.Size.ToString(CultureInfo.InvariantCulture),
                CsvEscape(orderIds),
                CsvEscape(postcodes),
                CsvEscape(st.DriverId),
                CsvEscape(st.LockReason));
        }

        private static string FormatOrderRow(Order o, Stack st)
        {
            return string.Join(',',
                CsvEscape(o.OrderId),
                CsvEscape(o.Restaurant),
                CsvEscape(o.FirstSeenUtc.ToString("o")),
                CsvEscape(st.Id),
                CsvEscape(o.Corridor),
                CsvEscape(o.Postcode),
                CsvEscape($"{o.Address}, {o.City}"),
                CsvEscape(o.DriverId),
                CsvEscape(o.LockReason));
        }
    }
}





