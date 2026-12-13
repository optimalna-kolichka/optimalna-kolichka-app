namespace Basket.Domain.Models;

/// <summary>Географска точка (WGS84).</summary>
public record GeoPoint(double Lat, double Lon);

/// <summary>Мерна единица: кг, л, бр или „оп“ за общ продукт без разпознато количество (т. 5.1).</summary>
public enum UnitOfMeasure : short { Kg = 1, L = 2, Pc = 3, Pack = 4 }

/// <summary>Режим на оптимизацията (FR-14): А = кола, Б = пеша.</summary>
public enum OptimizationMode : short { Car = 1, Walk = 2 }
