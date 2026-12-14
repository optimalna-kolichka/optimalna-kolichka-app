namespace Basket.Domain.Interfaces;

// Външните услуги (т. 4.2.1, т. 4.3). В тестовете се заменят с Moq.
// Методите се добавят заедно с модула, който ползва клиента.

/// <summary>Архивите на КЗП: GET {Kzp:BaseUrl}{yyyy-MM-dd}.zip, таймаут 120 s.</summary>
public interface IKzpOpenDataClient
{
    Task<byte[]> DownloadArchiveAsync(
        DateOnly day,
        CancellationToken ct);
}
/// <summary>OSM Nominatim: до 1 заявка/с, задължителен User-Agent, приоритетна и фонова опашка.</summary>
public interface INominatimClient { }

/// <summary>OSM Overpass API: само резерва за обекти.</summary>
public interface IOverpassClient { }
