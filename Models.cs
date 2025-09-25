using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

#nullable enable

namespace StackerUI
{
    public sealed class Config
    {
        public ApiConfig api { get; set; } = new();
        public RestaurantConfig restaurant { get; set; } = new();
        public List<DriverConfig> drivers { get; set; } = new();
        public StackingConfig stacking { get; set; } = new();
    }

    public sealed class ApiConfig
    {
        public string base_url { get; set; } = "https://api.sitedish.nl/api/v1";
        public string token_path { get; set; } = "/token";
        public string deliveries_recent_path { get; set; } = "/courierDeliveries";
        public string scope { get; set; } = "r_delivery";
        public string client_id { get; set; } = "";
        public string client_secret { get; set; } = "";
        public int poll_seconds { get; set; } = 5;
    }

    public sealed class RestaurantConfig
    {
        public string name { get; set; } = "";
        public string address { get; set; } = "";
    }

    public sealed class DriverConfig
    {
        public string id { get; set; } = "";
        public string name { get; set; } = "";
    }

    public sealed class StackingConfig
    {
        public int max_stack_size { get; set; } = 3;
        public int forming_window_minutes { get; set; } = 30;
        public int oldest_cap_minutes_when_multi { get; set; } = 20;
        public List<string> center_postcodes { get; set; } = new() { "9711", "9712" };
        public int disappearance_grace_seconds { get; set; } = 300;
        public int prep_minutes { get; set; } = 10;
        public int delivery_minutes { get; set; } = 15;
    }

    public sealed class DeliveryRaw
    {
        public string uuid { get; set; } = "";
        public string orderId { get; set; } = "";
        public string type { get; set; } = "delivery";
        public string status { get; set; } = "";
        public string restaurantName { get; set; } = "";
        public string addressLine { get; set; } = "";
        public string postcode { get; set; } = "";
        public string city { get; set; } = "";
        public DateTime? createdAt { get; set; } = null;
        public DateTime? confirmedTime { get; set; } = null;
        public bool requestedAsap { get; set; } = false;
    }

    public sealed class Order : INotifyPropertyChanged
    {
        public string OrderId { get; set; } = "";
        public string Uuid { get; set; } = "";
        public string Restaurant { get; set; } = "";
        public string Address { get; set; } = "";
        public string Postcode { get; set; } = "";
        public string City { get; set; } = "";
        public string Corridor { get; set; } = "UNKNOWN";
        public string Status { get; set; } = "";
        public bool IsDelivery { get; set; } = true;
        public bool RequestedAsap { get; set; } = false;

        public DateTime FirstSeenUtc { get; set; } = DateTime.UtcNow;
        public DateTime? ConfirmedTimeUtc { get; set; } = null;
        public DateTime? PromisedDoorTimeUtc { get; set; } = null;
        public DateTime? DueByUtc { get; set; } = null;

        private DateTime? _promoteAtUtc;
        public DateTime? PromoteAtUtc
        {
            get => _promoteAtUtc;
            set
            {
                _promoteAtUtc = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SecondsUntilPromote));
            }
        }

        public string? StackId { get; set; } = null;
        public bool IsLocked { get; set; } = false;

        public string? DriverId { get; set; } = null;
        public string? LockReason { get; set; } = null;

        public int SecondsUntilPromote
        {
            get
            {
                if (PromoteAtUtc == null) return 0;
                var seconds = (int)Math.Ceiling((PromoteAtUtc.Value - DateTime.UtcNow).TotalSeconds);
                return seconds < 0 ? 0 : seconds;
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public Order Snapshot()
        {
            return new Order
            {
                OrderId = OrderId,
                Uuid = Uuid,
                Restaurant = Restaurant,
                Address = Address,
                Postcode = Postcode,
                City = City,
                Corridor = Corridor,
                Status = Status,
                IsDelivery = IsDelivery,
                RequestedAsap = RequestedAsap,
                FirstSeenUtc = FirstSeenUtc,
                ConfirmedTimeUtc = ConfirmedTimeUtc,
                PromisedDoorTimeUtc = PromisedDoorTimeUtc,
                DueByUtc = DueByUtc,
                PromoteAtUtc = PromoteAtUtc,
                StackId = StackId,
                IsLocked = IsLocked,
                DriverId = DriverId,
                LockReason = LockReason
            };
        }
    }

    public sealed class Stack
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Corridor { get; set; } = "UNKNOWN";
        public List<Order> Orders { get; } = new();
        public List<Order> FrozenOrders { get; } = new();
        public DateTime OpenedUtc { get; set; } = DateTime.UtcNow;

        public bool IsLocked { get; set; } = false;
        public DateTime? ClosedUtc { get; set; } = null;

        public string? DriverId { get; set; } = null;
        public string? LockReason { get; set; } = null;

        public int Size => Orders.Count;
    }

    public sealed class StackDisplay
    {
        public StackDisplay(Stack stack, TimeSpan? timeUntilLock)
        {
            Stack = stack;
            TimeUntilLock = timeUntilLock;
        }

        public Stack Stack { get; }
        public TimeSpan? TimeUntilLock { get; }

        public string Corridor => Stack.Corridor;
        public bool IsLocked => Stack.IsLocked;
        public string? LockReason => Stack.LockReason;
        public IReadOnlyList<Order> Orders => Stack.IsLocked ? Stack.FrozenOrders : Stack.Orders;
    }

    public sealed class ScheduledDisplay
    {
        public ScheduledDisplay(Order order, DateTime promoteAtUtc)
        {
            Order = order;
            PromoteAtUtc = promoteAtUtc;
        }

        public Order Order { get; }
        public DateTime PromoteAtUtc { get; }

        public TimeSpan TimeUntil
        {
            get
            {
                var remaining = PromoteAtUtc - DateTime.UtcNow;
                return remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
            }
        }
    }
}


