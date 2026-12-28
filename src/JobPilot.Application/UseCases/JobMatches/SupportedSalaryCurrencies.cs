using System.Collections.Frozen;

namespace JobPilot.Application.UseCases.JobMatches;

/// <summary>Recognized current salary currency codes; this does not establish source evidence.</summary>
public static class SupportedSalaryCurrencies
{
    // SIX ISO 4217 List One, published 2026-09-17. See docs/PROGRESS.md for scope and maintenance.
    private static readonly FrozenSet<string> Codes = string.Join(" ",
    [
        "AED AFN ALL AMD AOA ARS AUD AWG AZN BAM BBD BDT",
        "BHD BIF BMD BND BOB BRL BSD BTN BWP BYN BZD CAD",
        "CDF CHF CLP CNY COP CRC CUP CVE CZK DJF DKK DOP",
        "DZD EGP ERN ETB EUR FJD FKP GBP GEL GHS GIP GMD",
        "GNF GTQ GYD HKD HNL HTG HUF IDR ILS INR IQD IRR",
        "ISK JMD JOD JPY KES KGS KHR KMF KPW KRW KWD KYD",
        "KZT LAK LBP LKR LRD LSL LYD MAD MDL MGA MKD MMK",
        "MNT MOP MRU MUR MVR MWK MXN MYR MZN NAD NGN NIO",
        "NOK NPR NZD OMR PAB PEN PGK PHP PKR PLN PYG QAR",
        "RON RSD RUB RWF SAR SBD SCR SDG SEK SGD SHP SLE",
        "SOS SRD SSP STN SVC SYP SZL THB TJS TMT TND TOP",
        "TRY TTD TWD TZS UAH UGX USD UYU UZS VED VES VND",
        "VUV WST XAF XCD XCG XOF XPF YER ZAR ZMW ZWG",
    ]).Split(' ').ToFrozenSet(StringComparer.Ordinal);

    public static bool Contains(string? code) => code is not null && Codes.Contains(code);
}
