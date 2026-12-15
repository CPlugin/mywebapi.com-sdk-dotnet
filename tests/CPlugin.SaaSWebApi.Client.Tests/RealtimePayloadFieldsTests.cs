using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using CPlugin.SaaSWebApi.Client;
using Xunit;

namespace CPlugin.SaaSWebApi.Client.Tests;

// * The v2 hub payloads carry the whole server record. These tests feed messages shaped like the server's
//   output — camelCase names, enums by name, byte arrays as base64, nested weekday/session lists, 64-bit
//   values above 2^53 — and check the values a consumer reads, not just the property types.
public class RealtimePayloadFieldsTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Web)!;

    private static string Write<T>(T value) => JsonSerializer.Serialize(value, Web);

    // ---------------- MT4 ----------------

    [Fact]
    public void Mt4TradePayload_ReadsWholeRecord()
    {
        var p = Read<TradeUpdatePayload>("""
        {
          "kind":"Updated","order":1101,"login":5001,"symbol":"EURUSD","cmd":"BuyStop",
          "volumeLots":0.5,"openPrice":1.0812,"openTime":"2026-12-01T10:00:00","sl":1.07,"tp":1.09,
          "closePrice":0,"closeTime":"2026-12-01T10:00:00","commission":-1.5,"storage":-0.25,
          "profit":12.25,"taxes":0.1,"comment":"from EA",
          "state":"ClosedPart","reason":"Dealer","activationType":"Stopout",
          "magic":42,"marginRate":1.5,"digits":5,"expiration":"2026-12-20T00:00:00",
          "timeStamp":"2026-12-15T08:30:00","commissionAgent":0.25,
          "gatewayVolume":250000,"gatewayVolumeLots":2.5,"gatewayOrder":77,
          "gatewayOpenPrice":101,"gatewayClosePrice":99,
          "convRates":[1.0,0.85,110.5],"convReserv":"AQIDBA==","apiData":[7,8,9]
        }
        """);

        Assert.Equal(TradeUpdateKind.Updated, p.Kind);
        Assert.Equal(1101, p.Order);
        Assert.Equal(TradeCommand.BuyStop, p.Command);
        Assert.Equal(-1.5, p.Commission);
        Assert.Equal(-0.25, p.Storage);

        Assert.Equal((int)TradeRecordState.ClosedPart, p.State);
        Assert.Equal(TradeRecordState.ClosedPart, p.RecordState);
        Assert.Equal((int)TradeRecordReason.Dealer, p.Reason);
        Assert.Equal(TradeRecordReason.Dealer, p.ReasonKind);
        Assert.Equal((int)ActivationType.Stopout, p.ActivationType);
        Assert.Equal(ActivationType.Stopout, p.Activation);

        Assert.Equal(42, p.Magic);
        Assert.Equal(1.5, p.MarginRate);
        Assert.Equal(5, p.Digits);
        Assert.Equal(new DateTime(2026, 12, 20), p.Expiration);
        Assert.Equal(new DateTime(2026, 12, 15, 8, 30, 0), p.TimeStamp);
        Assert.Equal(0.25, p.CommissionAgent);
        Assert.Equal(250000, p.GatewayVolume);
        Assert.Equal(2.5m, p.GatewayVolumeLots);
        Assert.Equal(77, p.GatewayOrder);
        Assert.Equal((short)101, p.GatewayOpenPrice);
        Assert.Equal((short)99, p.GatewayClosePrice);
        Assert.Equal(new[] { 1.0, 0.85, 110.5 }, p.ConvRates);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, p.ConvReserv);
        Assert.Equal(new[] { 7, 8, 9 }, p.ApiData);
    }

    [Theory]
    [InlineData("\"OpenNormal\"", 0, (int)TradeRecordState.OpenNormal)]
    [InlineData("\"deleted\"", 6, (int)TradeRecordState.Deleted)]
    [InlineData("2", 2, 2)]
    [InlineData("\"FutureState\"", -1, -1)]
    public void Mt4TradeState_ReadsNameOrNumber(string raw, int number, int typed)
    {
        var p = Read<TradeUpdatePayload>($"{{\"state\":{raw}}}");
        Assert.Equal(number, p.State);
        Assert.Equal(typed, (int)p.RecordState);
    }

    [Fact]
    public void Mt4TradeActivation_ReadsNegativeRollbackValues()
    {
        var byName = Read<TradeUpdatePayload>("{\"activationType\":\"StopOutRollback\"}");
        Assert.Equal(-4, byName.ActivationType);
        Assert.Equal(ActivationType.StopOutRollback, byName.Activation);

        var byNumber = Read<TradeUpdatePayload>("{\"activationType\":-3}");
        Assert.Equal(ActivationType.PendingRollback, byNumber.Activation);
    }

    [Fact]
    public void Mt4UserPayload_ReadsCredentialsAndReservedBlocks()
    {
        var p = Read<UserUpdatePayload>("""
        {
          "kind":"Added","login":5001,"group":"real\\standard","name":"Ivan Petrov","country":"ES",
          "leverage":100,"balance":10000.5,"credit":0,"enabled":true,"readOnly":false,
          "regDate":"2026-11-01T09:00:00","lastDate":"2026-12-14T22:00:00",
          "email":"ivan@example.test","phone":"+34 600 000 000","comment":"kyc ok",
          "enableFlags":7,"enableChangePassword":-1,"enableOtp":3,
          "enableReserved":[1,2],"timeStamp":"2026-12-15T07:00:00",
          "city":"Malaga","state":"Andalucia","zipCode":"29001","address":"Calle 1",
          "leadSource":"web","id":"ID-77","status":"active","agentAccount":9001,"lastIp":-1062731775,
          "prevMonthBalance":9000,"prevBalance":9500,"interestRate":2.5,"taxes":3.5,
          "prevMonthEquity":9100,"prevEquity":9600,"reserved2":"AAECAwQFBgcICQoLDA0ODw==",
          "sendReports":2,"userColor":16711680,"unused":"AQID",
          "password":"cGFzc3dvcmQ=","passwordInvestor":"aW52ZXN0b3I=","passwordPhone":"7777",
          "otpSecret":"b3Rw", "apiData":"BAA=", "secureReserved":"secure","mqid":123456
        }
        """);

        Assert.Equal(7, p.EnableFlags);
        // * Enable flags are the raw integers the trade server reports, not booleans: -1 and 3 stay as sent.
        Assert.Equal(-1, p.EnableChangePassword);
        Assert.Equal(3, p.EnableOtp);
        Assert.Equal(new[] { 1, 2 }, p.EnableReserved);
        Assert.Equal(new DateTime(2026, 12, 15, 7, 0, 0), p.TimeStamp);
        Assert.Equal("Malaga", p.City);
        Assert.Equal("29001", p.ZipCode);
        Assert.Equal("ID-77", p.Id);
        Assert.Equal(9001, p.AgentAccount);
        Assert.Equal(-1062731775, p.LastIp);
        Assert.Equal(Enumerable.Range(0, 16).Select(i => (byte)i).ToArray(), p.Reserved2);
        Assert.Equal(16, p.Reserved2!.Length);
        Assert.Equal(16711680, p.UserColor);
        Assert.Equal(2, p.SendReports);

        Assert.Equal(new byte[] { 1, 2, 3 }, p.Unused);
        Assert.Equal("password", System.Text.Encoding.UTF8.GetString(p.Password!));
        Assert.Equal(8, p.Password!.Length);
        Assert.Equal("investor", System.Text.Encoding.UTF8.GetString(p.PasswordInvestor!));
        Assert.Equal("7777", p.PasswordPhone);
        Assert.Equal("otp", System.Text.Encoding.UTF8.GetString(p.OtpSecret!));
        Assert.Equal(new byte[] { 4, 0 }, p.ApiData);
        Assert.Equal("secure", p.SecureReserved);
        Assert.Equal(123456u, p.Mqid);
    }

    [Fact]
    public void Mt4SymbolPayload_ReadsEnumNamesAndNestedSessions()
    {
        var p = Read<SymbolUpdatePayload>("""
        {
          "kind":"Updated","symbol":"EURUSD","description":"Euro vs US Dollar","currency":"USD",
          "digits":5,"tradeMode":"Full","spread":12,"stopsLevel":30,"freezeLevel":0,
          "contractSize":100000,"tickValue":10,"tickSize":0.00001,
          "marginInitial":1000,"marginMaintenance":500,
          "source":"MetaQuotes","type":2,"backgroundColor":0,"count":1000,"countOriginal":1000,
          "realtime":1,"starting":"2020-01-01T00:00:00","expiration":"2030-01-01T00:00:00",
          "profitCalculationMode":"CFD","profitReserved":0,"filter":1,"filterCounter":0,
          "filterLimit":0.5,"filterSmoothing":2,"filterReserved":0.25,"logging":1,"spreadBalance":0,
          "symbolExecMode":"Instant","swapEnable":1,"swapType":"Points","swapLong":-1.5,"swapShort":0.5,
          "swapRollover3Days":3,"gtcMode":"Daily","marginCalculationMode":"CFDIndex",
          "marginHedged":500,"marginDivider":1,"percentage":0,"point":0.00001,"multiply":1,
          "bidTickValue":10,"askTickValue":10,"longOnly":0,"instantMaxVolume":50,
          "marginCurrency":"USD","marginHedgedStrong":0,"valueDate":"2026-12-17T00:00:00",
          "quotesDelay":0,"swapOpenPrice":0,"swapVariationMargin":0,
          "sessions":[
            {"dayOfWeek":0,"quoteOvernight":0,"tradeOvernight":0,"reserved":[0,0],
             "quote":[{"openHour":22,"openMinute":0,"closeHour":23,"closeMinute":59}],
             "trade":[{"openHour":0,"openMinute":0,"closeHour":0,"closeMinute":0}]},
            {"dayOfWeek":1,"quoteOvernight":1,"tradeOvernight":0,"reserved":[],
             "quote":[{"openHour":1,"openMinute":0,"closeHour":23,"closeMinute":59}],"trade":[]}
          ],
          "unused":[5,6],"externalUnused":[7]
        }
        """);

        Assert.Equal((int)CPlugin.SaaSWebApi.Client.TradeMode.Full, p.TradeMode);
        Assert.Equal("MetaQuotes", p.Source);
        Assert.Equal(2, p.Type);
        Assert.Equal(new DateTime(2020, 1, 1), p.Starting);
        Assert.Equal(new DateTime(2030, 1, 1), p.Expiration);
        Assert.Equal((int)ProfitCalculationMode.CFD, p.ProfitCalculationMode);
        Assert.Equal(ProfitCalculationMode.CFD, p.ProfitCalculation);
        Assert.Equal(0.25f, p.FilterReserved);
        Assert.Equal(SymbolExecMode.Instant, p.SymbolExecution);
        Assert.Equal(SwapType.Points, p.Swap);
        Assert.Equal(-1.5, p.SwapLong);
        Assert.Equal(3, p.SwapRollover3Days);
        Assert.Equal(GTCMode.Daily, p.Gtc);
        Assert.Equal(MarginCalculationMode.CFDIndex, p.MarginCalculation);
        Assert.Equal(0.00001, p.Point);
        Assert.Equal(50, p.InstantMaxVolume);
        Assert.Equal(new DateTime(2026, 12, 17), p.ValueDate);

        Assert.Equal(2, p.Sessions!.Count);
        var sunday = p.Sessions[0];
        Assert.Equal(0, sunday.DayOfWeek);
        Assert.Equal(new[] { 0, 0 }, sunday.Reserved);
        var sundayQuote = Assert.Single(sunday.Quote!);
        Assert.Equal(22, sundayQuote.OpenHour);
        Assert.Equal(59, sundayQuote.CloseMinute);
        Assert.Equal(1, p.Sessions[1].QuoteOvernight);
        Assert.Empty(p.Sessions[1].Trade!);

        Assert.Equal(new[] { 5, 6 }, p.Unused);
        Assert.Equal(new[] { 7 }, p.ExternalUnused);
    }

    [Fact]
    public void Mt4SymbolPayload_ReadsNumericEnums()
    {
        var p = Read<SymbolUpdatePayload>(
            "{\"profitCalculationMode\":1,\"symbolExecMode\":0,\"swapType\":2,\"gtcMode\":1,\"marginCalculationMode\":3}");

        Assert.Equal(ProfitCalculationMode.CFD, p.ProfitCalculation);
        Assert.Equal(SymbolExecMode.Request, p.SymbolExecution);
        Assert.Equal(SwapType.Interest, p.Swap);
        Assert.Equal(GTCMode.GTC, p.Gtc);
        Assert.Equal(MarginCalculationMode.CFDIndex, p.MarginCalculation);
    }

    // ---------------- MT5 ----------------

    [Fact]
    public void Mt5UserPayload_ReadsTailFieldsIncludingUnsignedAndCredentials()
    {
        var p = Read<MT5UserUpdatePayload>("""
        {
          "kind":"Restored","login":5001,"group":"real","name":"Ivan Petrov",
          "leverage":100,"balance":10000.5,"credit":0,
          "registration":"2026-11-01T09:00:00","lastAccess":"2026-12-14T22:00:00",
          "certSerialNumber":9007199254740993,"account":"EXT-1","id":"ID-77","color":16711680,
          "interestRate":2.5,"commissionDaily":1.5,"commissionMonthly":30,
          "commissionAgentDaily":0.5,"commissionAgentMonthly":10,
          "balancePrevDay":9500,"balancePrevMonth":9000,"equityPrevDay":9600,"equityPrevMonth":9100,
          "lastIp":"203.0.113.9","leadCampaign":"winter","leadSource":"web",
          "phonePassword":"7777","otpSecret":"S3CR3T","mqid":"MQ-1"
        }
        """);

        Assert.Equal(MT5UserUpdateKind.Restored, p.Kind);
        Assert.Equal(9007199254740993UL, p.CertSerialNumber);
        Assert.Equal("EXT-1", p.Account);
        Assert.Equal("ID-77", p.Id);
        Assert.Equal(16711680u, p.Color);
        Assert.Equal(2.5, p.InterestRate);
        Assert.Equal(30, p.CommissionMonthly);
        Assert.Equal(10, p.CommissionAgentMonthly);
        Assert.Equal(9000, p.BalancePrevMonth);
        Assert.Equal(9100, p.EquityPrevMonth);
        Assert.Equal("203.0.113.9", p.LastIp);
        Assert.Equal("winter", p.LeadCampaign);
        Assert.Equal("web", p.LeadSource);
        Assert.Equal("7777", p.PhonePassword);
        Assert.Equal("S3CR3T", p.OtpSecret);
        Assert.Equal("MQ-1", p.Mqid);
    }

    [Fact]
    public void Mt5DealPayload_ReadsGatewayAndMarketTail()
    {
        var p = Read<MT5DealUpdatePayload>("""
        {
          "kind":"Added","deal":8001,"login":5001,"action":"Buy","entry":"In","reason":"Client",
          "time":"2026-12-15T10:00:00","symbol":"EURUSD","digits":5,
          "volume":"100","volumeExt":9223372036854775808,"profit":12.5,
          "comment":"c","gateway":"GW1","flags":3,
          "obsoleteValue":1.25,"priceGateway":1.0813,"actionGateway":2,"volumeGatewayExt":9223372036854775808,
          "marketBid":1.0811,"marketAsk":1.0812,"marketLast":1.08115,
          "modificationFlags":"Price, Volume"
        }
        """);

        Assert.Equal(9223372036854775808UL, p.VolumeExt);
        Assert.Equal(1.25, p.ObsoleteValue);
        Assert.Equal(1.0813, p.PriceGateway);
        Assert.Equal(2u, p.ActionGateway);
        Assert.Equal(9223372036854775808UL, p.VolumeGatewayExt);
        Assert.Equal(1.0811, p.MarketBid);
        Assert.Equal(1.08115, p.MarketLast);
        Assert.Equal("Price, Volume", p.ModificationFlags);
    }

    [Fact]
    public void Mt5OrderPayload_ReadsActivationTail()
    {
        var p = Read<MT5OrderUpdatePayload>("""
        {
          "kind":"Updated","order":7001,"login":5001,"symbol":"EURUSD","state":"Placed",
          "type":"Limit","typeTime":"Specified","timeSetup":"2026-12-15T09:00:00",
          "priceOrder":1.08,"volumeInitial":100,
          "activationMode":3,"activationTime":"2026-12-16T09:00:00","activationPrice":1.085,
          "activationFlags":"Price, Time","positionById":9007199254740993,
          "modificationFlags":"Price"
        }
        """);

        Assert.Equal(3u, p.ActivationMode);
        Assert.Equal(new DateTime(2026, 12, 16, 9, 0, 0), p.ActivationTime);
        Assert.Equal(1.085, p.ActivationPrice);
        Assert.Equal("Price, Time", p.ActivationFlags);
        Assert.Equal(9007199254740993UL, p.PositionById);
        Assert.Equal("Price", p.ModificationFlags);
    }

    [Fact]
    public void Mt5PositionPayload_ReadsContractAndGatewayTail()
    {
        var p = Read<MT5PositionUpdatePayload>("""
        {
          "kind":"Deleted","position":9001,"login":5001,"symbol":"EURUSD","action":"Buy",
          "priceOpen":0,"volume":0,"modificationFlags":"None",
          "digits":5,"digitsCurrency":2,"contractSize":100000,
          "obsoleteValue":0.5,"activationFlags":"Price","actionGateway":4,
          "priceGateway":1.0795,"volumeGatewayExt":9223372036854775808
        }
        """);

        Assert.Equal(5u, p.Digits);
        Assert.Equal(2u, p.DigitsCurrency);
        Assert.Equal(100000, p.ContractSize);
        Assert.Equal(0.5, p.ObsoleteValue);
        Assert.Equal("Price", p.ActivationFlags);
        Assert.Equal(4u, p.ActionGateway);
        Assert.Equal(1.0795, p.PriceGateway);
        Assert.Equal(9223372036854775808UL, p.VolumeGatewayExt);
        Assert.Equal("None", p.ModificationFlags);
    }

    [Fact]
    public void Mt5SymbolPayload_ReadsSessionListsAndMarginDictionaries()
    {
        var p = Read<MT5SymbolUpdatePayload>("""
        {
          "kind":"Updated","symbol":"EURUSD","digits":5,"tradeMode":"Full","spread":12,
          "volumeStep":100,"tickSize":0.00001,"timeStart":"2020-01-01T00:00:00",
          "timeExpiration":"2030-01-01T00:00:00",
          "marginRateInitial":{"Forex":1,"CFD":0.5},
          "marginRateMaintenance":{"Forex":0.5,"CFD":0.25},
          "swapLong":-1.5,"swapShort":0.5,"swap3Day":"Wednesday",
          "isin":"XS0000000001","international":"EURUSD spot","basis":"EUR",
          "source":"MetaQuotes","page":"forex","currencyBaseDigits":2,"currencyProfitDigits":2,
          "currencyMarginDigits":2,"color":255,"colorBackground":0,"point":0.00001,"multiply":1,
          "tickFlags":"Bid, Ask","tickBookDepth":10,"filterSoft":0,"filterHard":0,"filterDiscard":50,
          "fillFlags":"Fok, Ioc","expirFlags":"Gtc, Day","quotesTimeout":0,
          "marginFlags":"Retail","marginStop":50,"marginStopLimit":0,
          "sessionQuote":[
            [{"open":1320,"openHours":22,"openMinutes":0,"close":1439,"closeHours":23,"closeMinutes":59}],
            [{"open":60,"openHours":1,"openMinutes":0,"close":1439,"closeHours":23,"closeMinutes":59}]
          ],
          "sessionTrade":[
            [{"open":1320,"openHours":22,"openMinutes":0,"close":1439,"closeHours":23,"closeMinutes":59}],
            []
          ],
          "reFlags":"All","reTimeout":5,"ieCheckMode":"Bid","ieTimeout":1000,
          "ieSlipProfit":10,"ieSlipLosing":10,"ieVolumeMax":50,"priceSettle":1.08,
          "priceLimitMax":1.2,"priceLimitMin":0.9,"tradeFlags":"DlrStops","orderFlags":"FifoClose",
          "optionsMode":"Disabled","priceStrike":1.0,"marginRateLiquidity":1.1,
          "faceValue":1000,"accruedInterest":2.5,"spliceType":"None","spliceTimeType":"Days",
          "spliceTimeDays":0,"marginHedged":500,"marginRateCurrency":1,"filterGap":0,
          "filterGapTicks":0,"chartMode":"Bid","ieFlags":"None","ieVolumeMaxExt":9223372036854775808,
          "category":"Forex","exchange":"OTC","cfi":"FXXX","sector":"Tech","industry":"Software",
          "country":"US","subscriptionsDelay":0,"swapYearDays":360,"swapFlags":"Points",
          "swapRateSunday":0.1,"swapRateMonday":0.2,"swapRateTuesday":0.3,"swapRateWednesday":0.9,
          "swapRateThursday":0.4,"swapRateFriday":0.5,"swapRateSaturday":0.6
        }
        """);

        Assert.Equal(2, p.MarginRateInitial!.Count);
        Assert.Equal(0.5, p.MarginRateInitial["CFD"]);
        Assert.Equal(0.25, p.MarginRateMaintenance!["CFD"]);
        Assert.Equal("Wednesday", p.Swap3Day);
        Assert.Equal("XS0000000001", p.Isin);
        Assert.Equal(255u, p.Color);
        Assert.Equal("Bid, Ask", p.TickFlags);
        Assert.Equal("Fok, Ioc", p.FillFlags);
        Assert.Equal(50.0, p.MarginStop);

        Assert.Equal(2, p.SessionQuote!.Count);
        var firstWindow = Assert.Single(p.SessionQuote[0]);
        Assert.Equal(1320u, firstWindow.Open);
        Assert.Equal(23u, firstWindow.CloseHours);
        Assert.Equal(59u, firstWindow.CloseMinutes);
        Assert.Empty(p.SessionTrade![1]);

        Assert.Equal("All", p.ReFlags);
        Assert.Equal(9223372036854775808UL, p.IeVolumeMaxExt);
        Assert.Equal("FXXX", p.Cfi);
        Assert.Equal("Software", p.Industry);
        Assert.Equal(0.9, p.SwapRateWednesday);
        Assert.Equal(0.6, p.SwapRateSaturday);
    }

    // * The login is unsigned on the wire (0.10.0 breaking change): a consumer binds it to `ulong` and the
    //   largest values the trade server can send survive both directions.
    [Fact]
    public void Mt5MarginCallPayload_LoginBindsAsUnsignedForConsumers()
    {
        var p = Read<MT5MarginCallPayload>("{\"login\":18446744073709551615,\"type\":\"StopOut\",\"direction\":\"Enter\"}");

        ulong login = p.Login; // * consumer code, not a cast
        Assert.Equal(ulong.MaxValue, login);
        Assert.True(login > long.MaxValue);
        Assert.Equal("StopOut", p.Type);
        Assert.Equal("Enter", p.Direction);

        var json = Write(new MT5MarginCallPayload(9223372036854775808UL, "MarginCall", "Leave"));
        Assert.Contains("\"login\":9223372036854775808", json);
        Assert.Equal(9223372036854775808UL, Read<MT5MarginCallPayload>(json).Login);
    }

    // * The per-application ApiData store: { appId, id, bits } with the 64 bits as exactly 16 lowercase
    //   hex digits, and the list itself null when the record holds nothing.
    [Fact]
    public void Mt5ApiData_IsReadOnEveryRecordFeed()
    {
        const string store =
            "\"apiData\":[{\"appId\":1,\"id\":15,\"bits\":\"40934a456d5cfaad\"}," +
            "{\"appId\":4095,\"id\":1,\"bits\":\"ffffffffffffffff\"}]";

        var user = Read<MT5UserUpdatePayload>($"{{\"kind\":\"Updated\",{store}}}");
        var deal = Read<MT5DealUpdatePayload>($"{{\"kind\":\"Added\",\"deal\":5,{store}}}");
        var order = Read<MT5OrderUpdatePayload>($"{{\"kind\":\"Updated\",\"order\":6,{store}}}");
        var position = Read<MT5PositionUpdatePayload>($"{{\"kind\":\"Added\",\"position\":7,{store}}}");

        foreach (var entries in new[] { user.ApiData, deal.ApiData, order.ApiData, position.ApiData })
        {
            Assert.NotNull(entries);
            Assert.Equal(2, entries!.Count);
            Assert.Equal(1, entries[0].AppId);
            Assert.Equal(15, entries[0].Id);
            Assert.Equal("40934a456d5cfaad", entries[0].Bits);
            Assert.Equal(4095, entries[1].AppId);
            Assert.Equal(1, entries[1].Id);
            Assert.Equal("ffffffffffffffff", entries[1].Bits);
        }

        // * A consumer reads the stored 64 bits without a second encoding step.
        Assert.Equal(0x40934a456d5cfaadUL, ulong.Parse(user.ApiData![0].Bits, NumberStyles.HexNumber));
        Assert.Equal(ulong.MaxValue, ulong.Parse(user.ApiData![1].Bits, NumberStyles.HexNumber));
    }

    [Fact]
    public void Mt5ApiData_IsNullWhenTheRecordHoldsNone()
    {
        Assert.Null(Read<MT5UserUpdatePayload>("{\"kind\":\"Updated\"}").ApiData);
        Assert.Null(Read<MT5DealUpdatePayload>("{\"kind\":\"Updated\",\"apiData\":null}").ApiData);
        Assert.Null(Read<MT5OrderUpdatePayload>("{\"kind\":\"Updated\",\"apiData\":null}").ApiData);
        Assert.Null(Read<MT5PositionUpdatePayload>("{\"kind\":\"Updated\",\"apiData\":null}").ApiData);
        Assert.Empty(Read<MT5PositionUpdatePayload>("{\"kind\":\"Updated\",\"apiData\":[]}").ApiData!);
    }

    [Fact]
    public void Mt5ApiData_RoundTripsThroughWireNames()
    {
        var original = Read<MT5OrderUpdatePayload>("""
        {"kind":"Updated","order":6,
         "apiData":[{"appId":7,"id":3,"bits":"8000000000000000"}]}
        """);

        var json = Write(original);
        Assert.Contains("\"apiData\":[{\"appId\":7,\"id\":3,\"bits\":\"8000000000000000\"}]", json);

        var again = Read<MT5OrderUpdatePayload>(json);
        var entry = Assert.Single(again.ApiData!);
        Assert.Equal(7, entry.AppId);
        Assert.Equal(3, entry.Id);
        Assert.Equal(0x8000000000000000UL, ulong.Parse(entry.Bits, NumberStyles.HexNumber));
    }

    // * Reserved blocks the trade server returns as stored, and the external-account links of a user.
    [Fact]
    public void Mt5TickPayload_ReadsReservedWords()
    {
        var reserved = string.Join(",", Enumerable.Range(0, 26).Select(i => i == 25 ? "4294967295" : i.ToString()));
        var tick = Read<MT5TickPayload>($"{{\"symbol\":\"EURUSD\",\"bid\":1.1,\"ask\":1.1001,\"reserved\":[{reserved}]}}");

        Assert.Equal(26, tick.Reserved!.Length);
        Assert.Equal(0u, tick.Reserved[0]);
        Assert.Equal(24u, tick.Reserved[24]);
        Assert.Equal(uint.MaxValue, tick.Reserved[25]);

        var batch = Read<MT5TicksBatchPayload>($"{{\"symbol\":\"EURUSD\",\"ticks\":[{{\"symbol\":\"EURUSD\",\"reserved\":[{reserved}]}}]}}");
        Assert.Equal(uint.MaxValue, Assert.Single(batch.Ticks).Reserved![25]);

        Assert.Null(Read<MT5TickPayload>("{\"symbol\":\"EURUSD\"}").Reserved);
    }

    [Fact]
    public void Mt4SymbolSessionPayload_ReadsAlignBlock()
    {
        var p = Read<SymbolUpdatePayload>("""
        {"kind":"Updated","symbol":"EURUSD",
         "sessions":[{"dayOfWeek":1,
           "quote":[{"openHour":1,"openMinute":0,"closeHour":23,"closeMinute":59,
                     "align":[-32768,0,1,2,-1,0,32767]}],
           "trade":[]}]}
        """);

        var align = Assert.Single(p.Sessions![0].Quote!).Align;
        Assert.Equal(7, align!.Length);
        Assert.Equal(short.MinValue, align[0]);
        Assert.Equal((short)-1, align[4]);
        Assert.Equal(short.MaxValue, align[6]);

        Assert.Null(Read<SymbolUpdatePayload>(
            "{\"sessions\":[{\"quote\":[{\"openHour\":1}]}]}").Sessions![0].Quote![0].Align);
    }

    [Fact]
    public void Mt5UserPayload_ReadsExternalAccountsVisitorAndLimits()
    {
        var p = Read<MT5UserUpdatePayload>("""
        {"kind":"Updated","login":5001,
         "externalAccounts":[
           {"gatewayId":"18446744073709551615","account":"EXT-0001"},
           {"gatewayId":"0","account":"EXT-0002"}],
         "visitorID":"18446744073709551615","limitOrders":100,"limitPositionsValue":250000.5}
        """);

        Assert.Equal(2, p.ExternalAccounts!.Count);
        Assert.Equal("18446744073709551615", p.ExternalAccounts[0].GatewayId);
        Assert.Equal("EXT-0001", p.ExternalAccounts[0].Account);
        Assert.Equal(ulong.MaxValue, ulong.Parse(p.ExternalAccounts[0].GatewayId, CultureInfo.InvariantCulture));
        Assert.Equal(0UL, ulong.Parse(p.ExternalAccounts[1].GatewayId, CultureInfo.InvariantCulture));
        Assert.Equal("EXT-0002", p.ExternalAccounts[1].Account);

        // * The visitor identifier is a decimal string so the full unsigned 64-bit range survives.
        Assert.Equal("18446744073709551615", p.VisitorID);
        Assert.Equal(ulong.MaxValue, ulong.Parse(p.VisitorID!, CultureInfo.InvariantCulture));
        Assert.Equal(100u, p.LimitOrders);
        Assert.Equal(250000.5, p.LimitPositionsValue);

        var empty = Read<MT5UserUpdatePayload>("{\"kind\":\"Updated\",\"login\":5001}");
        Assert.Null(empty.ExternalAccounts);
        Assert.Null(empty.VisitorID);
        Assert.Equal(0u, empty.LimitOrders);
        Assert.Equal(0, empty.LimitPositionsValue);

        var json = Write(p);
        // * Names the hub writes: camelCase of the server's member names, so `VisitorID` is "visitorID".
        Assert.Contains("\"gatewayId\":\"18446744073709551615\"", json);
        Assert.Contains("\"visitorID\":\"18446744073709551615\"", json);
        Assert.Contains("\"limitPositionsValue\":250000.5", json);
        var again = Read<MT5UserUpdatePayload>(json);
        Assert.Equal(ulong.MaxValue, ulong.Parse(again.ExternalAccounts![0].GatewayId, CultureInfo.InvariantCulture));
        Assert.Equal(ulong.MaxValue, ulong.Parse(again.VisitorID!, CultureInfo.InvariantCulture));
    }

    // ---------------- Compatibility and round-trip ----------------

    [Fact]
    public void PayloadWithoutExtendedFields_KeepsWorking()
    {
        // * A message as 0.9.0 servers sent it: no extended fields at all.
        var trade = Read<TradeUpdatePayload>("{\"kind\":\"Added\",\"order\":1,\"login\":2,\"cmd\":\"Buy\"}");
        Assert.Equal(TradeUpdateKind.Added, trade.Kind);
        Assert.Equal(TradeCommand.Buy, trade.Command);
        Assert.Null(trade.ConvRates);
        Assert.Null(trade.ConvReserv);
        Assert.Null(trade.ApiData);
        Assert.Equal(0, trade.Magic);
        Assert.Null(trade.Expiration);

        var user = Read<UserUpdatePayload>("{\"kind\":\"Deleted\",\"login\":2}");
        Assert.Equal(UserUpdateKind.Deleted, user.Kind);
        Assert.Null(user.Password);
        Assert.Equal(0u, user.Mqid);
        Assert.Equal(0, user.EnableChangePassword);
        Assert.Equal(0, user.EnableOtp);
        Assert.Equal(0, user.SendReports);
        Assert.Null(user.Reserved2);
        Assert.Equal(string.Empty, user.SecureReserved);

        var symbol = Read<MT5SymbolUpdatePayload>("{\"kind\":\"Deleted\"}");
        Assert.Null(symbol.SessionQuote);
        Assert.Null(symbol.MarginRateInitial);
        Assert.Null(symbol.TickFlags);

        var deal = Read<MT5DealUpdatePayload>("{\"kind\":\"Deleted\",\"deal\":5}");
        Assert.Null(deal.ModificationFlags);
        Assert.Null(deal.MarketLast);
    }

    [Fact]
    public void PayloadSerialization_RoundTripsThroughWireNames()
    {
        var original = Read<TradeUpdatePayload>("""
        {
          "kind":"Deleted","order":1101,"login":5001,"symbol":"EURUSD","cmd":"Balance",
          "volumeLots":1.5,"comment":"balance","state":"ClosedNormal","reason":"API",
          "activationType":"None","timeStamp":"2026-12-15T08:30:00",
          "convRates":[1.0],"convReserv":"AQID","apiData":[1]
        }
        """);

        var json = Write(original);
        Assert.Contains("\"kind\":\"Deleted\"", json);
        Assert.Contains("\"convReserv\":\"AQID\"", json);
        Assert.Contains("\"reason\":7", json); // * numeric fields stay numbers on the way out
        Assert.DoesNotContain("\"recordState\"", json); // * derived accessors are not part of the wire

        var again = Read<TradeUpdatePayload>(json);
        Assert.Equal(TradeUpdateKind.Deleted, again.Kind);
        Assert.Equal(TradeCommand.Balance, again.Command);
        Assert.Equal(TradeRecordState.ClosedNormal, again.RecordState);
        Assert.Equal(TradeRecordReason.API, again.ReasonKind);
        Assert.Equal(new byte[] { 1, 2, 3 }, again.ConvReserv);
        Assert.Equal(original.ConvRates, again.ConvRates);
    }

    [Fact]
    public void Mt5SymbolPayload_SerializationKeepsNestedSessionLists()
    {
        var p = Read<MT5SymbolUpdatePayload>("""
        {"kind":"Added","symbol":"EURUSD",
         "sessionQuote":[[{"open":60,"openHours":1,"openMinutes":0,"close":1439,"closeHours":23,"closeMinutes":59}]]}
        """);

        var again = Read<MT5SymbolUpdatePayload>(Write(p));
        var window = Assert.Single(Assert.Single(again.SessionQuote!));
        Assert.Equal(1u, window.OpenHours);
        Assert.Equal(1439u, window.Close);
    }
}
