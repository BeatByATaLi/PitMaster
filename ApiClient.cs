using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace StackerUI;

public sealed class TokenHolder
{
    public string AccessToken { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
}

public sealed class ApiClient
{
    private readonly Config cfg;
    private readonly HttpClient http = new();
    private TokenHolder? token;

    public ApiClient(Config cfg)
    {
        this.cfg = cfg;
    }

    public async Task EnsureToken()
    {
        if (token != null && token.ExpiresAt > DateTime.UtcNow.AddSeconds(60)) return;

        var tUrl = cfg.api.base_url.TrimEnd('/') + cfg.api.token_path;
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{cfg.api.client_id}:{cfg.api.client_secret}"));
        var req = new HttpRequestMessage(HttpMethod.Post, tUrl);
        req.Headers.Add("Authorization", $"Basic {basic}");
        req.Content = new StringContent(
            "grant_type=client_credentials&scope=" + Uri.EscapeDataString(cfg.api.scope),
            Encoding.UTF8,
            "application/x-www-form-urlencoded");

        var res = await http.SendAsync(req).ConfigureAwait(false);
        var body = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
            throw new Exception($"Token error {(int)res.StatusCode}: {body}");

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var tok = root.TryGetProperty("access_token", out var accessElement) ? accessElement.GetString() : null;
        if (string.IsNullOrWhiteSpace(tok))
            throw new Exception("Token response missing access_token");

        var expires = root.TryGetProperty("expires_in", out var expiresElement) ? expiresElement.GetInt32() : 3600;
        token = new TokenHolder
        {
            AccessToken = tok,
            ExpiresAt = DateTime.UtcNow.AddSeconds(Math.Max(60, expires))
        };
    }

    public async Task<string> GetCourierDeliveriesJson()
    {
        await EnsureToken().ConfigureAwait(false);

        var bearer = token?.AccessToken;
        if (string.IsNullOrWhiteSpace(bearer))
            throw new Exception("Bearer token not available after EnsureToken");

        var url = cfg.api.base_url.TrimEnd('/') + cfg.api.deliveries_recent_path;
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
        req.Headers.Accept.ParseAdd("application/json");

        var res = await http.SendAsync(req).ConfigureAwait(false);
        if (res.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            token = null;
            await EnsureToken().ConfigureAwait(false);

            bearer = token?.AccessToken;
            if (string.IsNullOrWhiteSpace(bearer))
                throw new Exception("Bearer token not available after refresh");

            req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
            req.Headers.Accept.ParseAdd("application/json");
            res = await http.SendAsync(req).ConfigureAwait(false);
        }

        var body = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
            throw new Exception($"Courier fetch failed: {(int)res.StatusCode} {res.ReasonPhrase} | {body}");

        return body;
    }

    public async Task<DeliveryRaw[]?> GetRecentCourierDeliveriesAsync()
    {
        var json = await GetCourierDeliveriesJson().ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<DeliveryRaw>();

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!TryExtractArray(root, out var arrayElement))
                return Array.Empty<DeliveryRaw>();

            var list = new List<DeliveryRaw>();
            foreach (var item in arrayElement.EnumerateArray())
            {
                var delivery = ParseDelivery(item);
                if (!string.IsNullOrWhiteSpace(delivery.orderId))
                    list.Add(delivery);
            }

            return list.ToArray();
        }
        catch (JsonException ex)
        {
            throw new Exception("Failed to parse courier deliveries payload", ex);
        }
    }

    private DeliveryRaw ParseDelivery(JsonElement element)
    {
        var map = ElementToMap(element);

        var orderMap = GetChildMap(map, "order");
        var customerMap = GetChildMap(orderMap, "customer");
        var customerAddressMap = customerMap != null ? GetChildMap(customerMap, "address") : null;

        var delivery = new DeliveryRaw();
        delivery.uuid = ValueAsString(map, "uuid", "id", "orderuuid", "deliveryuuid", "courierdeliveryuuid");

        delivery.orderId = Pick(
            ValueAsString(orderMap, "ordernumber", "orderid", "ordercode", "orderreference", "orderref", "id"),
            ValueAsString(map, "orderid", "ordernumber", "ordercode", "orderreference", "orderref", "id"),
            delivery.uuid);

        delivery.type = Pick(
            ValueAsString(orderMap, "ordertype", "deliverytype", "type"),
            ValueAsString(map, "type", "ordertype", "deliverytype"),
            "delivery");

        delivery.status = Pick(
            ValueAsString(map, "status", "state", "orderstatus"),
            ValueAsString(orderMap, "status", "orderstatus"));

        delivery.restaurantName = Pick(
            ValueAsString(map, "restaurantname", "restaurant", "merchant", "shop"),
            ValueAsString(orderMap, "restaurantname", "restaurant", "merchant", "shop"),
            cfg.restaurant?.name);

        var address = ExtractAddress(map, orderMap, customerMap, customerAddressMap);
        delivery.addressLine = Pick(
            address.line,
            CombineAddress(customerAddressMap),
            CombineAddress(customerMap),
            ValueAsString(orderMap, "addressline", "street", "streetname"),
            ValueAsString(map, "addressline", "street"));

        delivery.postcode = Pick(
            address.postalCode,
            ValueAsString(customerAddressMap, "postcode", "postalcode", "zip", "zipcode"),
            ValueAsString(customerMap, "postcode", "postalcode", "zip", "zipcode"),
            ValueAsString(orderMap, "postcode", "postalcode"),
            ValueAsString(map, "postcode", "postalcode"));

        delivery.city = Pick(
            address.city,
            ValueAsString(customerAddressMap, "city", "town", "locality"),
            ValueAsString(customerMap, "city", "town", "locality"),
            ValueAsString(orderMap, "city", "town", "locality"),
            ValueAsString(map, "city", "town", "locality"));

        delivery.requestedAsap = ValueAsBool(orderMap, "requestedasap", "asap", "isrequestedasap", "is_asap")
                               || ValueAsBool(map, "requestedasap", "asap", "isrequestedasap", "is_asap");

        var createdAt = ValueAsDateTime(map, "createdat", "requestedat", "orderdate", "receivedat", "firstseen");
        if (createdAt == null)
            createdAt = ValueAsDateTime(orderMap, "orderdate", "createdat", "receivedat", "requestedat");
        delivery.createdAt = createdAt;

        var confirmed = ValueAsDateTime(orderMap, "confirmedtime", "confirmedat", "promiseddeliverytime", "promisedtime", "pickupeta", "dueat");
        if (confirmed == null)
            confirmed = ValueAsDateTime(map, "confirmedtime", "confirmedat", "promiseddeliverytime", "promisedtime", "pickupeta", "dueat");
        if (confirmed == null)
            confirmed = createdAt;
        delivery.confirmedTime = confirmed;

        return delivery;
    }

    private static bool TryExtractArray(JsonElement root, out JsonElement arrayElement)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            arrayElement = root;
            return true;
        }

        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var candidate in new[] { "data", "items", "results", "deliveries", "courierdeliveries" })
            {
                if (root.TryGetProperty(candidate, out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    arrayElement = arr;
                    return true;
                }
            }
        }

        arrayElement = default;
        return false;
    }

    private static (string line, string postalCode, string city) ExtractAddress(
        Dictionary<string, JsonElement> rootMap,
        Dictionary<string, JsonElement>? orderMap,
        Dictionary<string, JsonElement>? customerMap,
        Dictionary<string, JsonElement>? customerAddressMap)
    {
        if (TryAddressFromMap(rootMap, out var direct)) return direct;
        if (orderMap != null && TryAddressFromMap(orderMap, out var orderAddress)) return orderAddress;

        if (customerAddressMap != null && TryAddressFromMap(customerAddressMap, out var nestedAddress))
            return nestedAddress;

        if (customerMap != null)
        {
            var line = CombineAddress(customerMap);
            var postal = ValueAsString(customerMap, "postcode", "postalcode", "zip", "zipcode");
            var city = ValueAsString(customerMap, "city", "town", "locality");
            if (!string.IsNullOrWhiteSpace(line) || !string.IsNullOrWhiteSpace(postal) || !string.IsNullOrWhiteSpace(city))
                return (line, postal, city);
        }

        return (string.Empty, string.Empty, string.Empty);
    }

    private static bool TryAddressFromMap(Dictionary<string, JsonElement> map, out (string line, string postalCode, string city) result)
    {
        foreach (var key in new[] { "deliveryaddress", "address", "customeraddress", "dropoffaddress", "destination", "location" })
        {
            if (!map.TryGetValue(Normalize(key), out var addressElement))
                continue;
            if (addressElement.ValueKind != JsonValueKind.Object)
                continue;

            var addressMap = ElementToMap(addressElement);
            var line = CombineAddress(addressMap);
            var postal = ValueAsString(addressMap, "postcode", "postalcode", "zip", "zipcode");
            var city = ValueAsString(addressMap, "city", "town", "locality");

            if (string.IsNullOrWhiteSpace(line) && string.IsNullOrWhiteSpace(postal) && string.IsNullOrWhiteSpace(city))
                continue;

            result = (line, postal, city);
            return true;
        }

        result = default;
        return false;
    }

    private static Dictionary<string, JsonElement>? GetChildMap(Dictionary<string, JsonElement>? map, string key)
    {
        if (map == null) return null;
        if (!map.TryGetValue(Normalize(key), out var element)) return null;
        if (element.ValueKind != JsonValueKind.Object) return null;
        return ElementToMap(element);
    }

    private static Dictionary<string, JsonElement> ElementToMap(JsonElement element)
    {
        var dict = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (element.ValueKind != JsonValueKind.Object)
            return dict;

        foreach (var prop in element.EnumerateObject())
        {
            var key = Normalize(prop.Name);
            if (!dict.ContainsKey(key))
                dict[key] = prop.Value;
        }

        return dict;
    }

    private static string Normalize(string name)
    {
        Span<char> buffer = stackalloc char[name.Length];
        var index = 0;
        foreach (var ch in name)
        {
            if (char.IsLetterOrDigit(ch))
                buffer[index++] = char.ToLowerInvariant(ch);
        }
        return new string(buffer[..index]);
    }

    private static string Pick(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
                return value.Trim();
        }
        return string.Empty;
    }

    private static string ValueAsString(Dictionary<string, JsonElement>? map, params string[] keys)
    {
        if (map == null) return string.Empty;
        foreach (var key in keys)
        {
            var normalized = Normalize(key);
            if (map.TryGetValue(normalized, out var value) && TryReadString(value, out var str))
                return str;
        }
        return string.Empty;
    }

    private static bool TryReadString(JsonElement element, out string result)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                result = element.GetString() ?? string.Empty;
                return true;
            case JsonValueKind.Number:
                result = element.GetRawText();
                return true;
            case JsonValueKind.True:
            case JsonValueKind.False:
                result = element.GetBoolean() ? "true" : "false";
                return true;
        }

        result = string.Empty;
        return false;
    }

    private static bool ValueAsBool(Dictionary<string, JsonElement>? map, params string[] keys)
    {
        if (map == null) return false;
        foreach (var key in keys)
        {
            var normalized = Normalize(key);
            if (!map.TryGetValue(normalized, out var value))
                continue;

            switch (value.ValueKind)
            {
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                case JsonValueKind.String:
                    var str = value.GetString();
                    if (bool.TryParse(str, out var b)) return b;
                    if (int.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i != 0;
                    break;
                case JsonValueKind.Number:
                    if (value.TryGetInt32(out var n)) return n != 0;
                    break;
            }
        }

        return false;
    }

    private static DateTime? ValueAsDateTime(Dictionary<string, JsonElement>? map, params string[] keys)
    {
        if (map == null) return null;
        foreach (var key in keys)
        {
            var normalized = Normalize(key);
            if (!map.TryGetValue(normalized, out var value))
                continue;

            switch (value.ValueKind)
            {
                case JsonValueKind.String:
                    var text = value.GetString();
                    if (string.IsNullOrWhiteSpace(text)) break;
                    if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
                        return parsed.ToUniversalTime();
                    if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsed))
                        return parsed.ToUniversalTime();
                    break;
                case JsonValueKind.Number:
                    if (value.TryGetInt64(out var number))
                    {
                        if (number > 10_000_000_000)
                            return DateTimeOffset.FromUnixTimeMilliseconds(number).UtcDateTime;
                        return DateTimeOffset.FromUnixTimeSeconds(number).UtcDateTime;
                    }
                    break;
            }
        }

        return null;
    }

    private static string CombineAddress(Dictionary<string, JsonElement>? addressMap)
    {
        if (addressMap == null) return string.Empty;

        var line1 = ValueAsString(addressMap, "line1", "street", "streetname", "addressline", "addressline1");
        var line2 = ValueAsString(addressMap, "line2", "addressline2");
        var number = ValueAsString(addressMap, "number", "housenumber", "streetnumber", "buildingnumber");
        var addition = ValueAsString(addressMap, "addition", "unit", "suite", "extra", "floor", "appartment", "apartment", "extraaddressinfo");

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(line1)) parts.Add(line1);
        if (!string.IsNullOrWhiteSpace(number)) parts.Add(number);
        if (!string.IsNullOrWhiteSpace(addition)) parts.Add(addition);
        if (!string.IsNullOrWhiteSpace(line2)) parts.Add(line2);

        return string.Join(" ", parts).Trim();
    }
}


