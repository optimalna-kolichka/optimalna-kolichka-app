# optimalna-kolichka-app
Mobile app for comparing grocery prices with an optimal shopping basket by price and distance. Course project in Software Technologies, FPMI, Technical University of Sofia.

## Документи

- Спецификация на софтуерните изисквания: [docs/spec](docs/spec)
- Архитектурен проект: [docs/architecture](docs/architecture)
- REST договорът (т. 4.2.2 от архитектурния проект): [docs/API.md](docs/API.md)

Кодът следва версия 1.1 на двата документа: имената на интерфейсите, таблиците, адресите и настройките са същите като там.

## Технологии (т. 2.2)

| Част | Технология |
|---|---|
| Сървър | C# 14, .NET 10, ASP.NET Core Web API |
| Данни | PostgreSQL 16, EF Core 10, Npgsql 10 |
| Вход и роли | ASP.NET Core Identity (cookie сесия), роли User и Admin |
| Клиент | HTML5, CSS3, JavaScript (ES2020), Leaflet.js, Chart.js, Web App Manifest, Service Worker |
| CSV | CsvHelper |
| Тестове | xUnit, Moq, WebApplicationFactory, Testcontainers (PostgreSQL), Stopwatch |
| Разгръщане и процес | Docker, Docker Compose, GitHub Issues, Projects, Pull Requests, GitHub Actions |

## Структура

```
├── src/
│   ├── Basket.Domain/              приложен и домейн слой (без база и без HTTP)
│   │   ├── Interfaces/             интерфейсите от т. 4.2.1, клиентите и репозиториите
│   │   ├── Models/                 типовете (record) на входа и изхода
│   │   └── Snapshot/               PriceSnapshotCache (т. 4.1.2)
│   ├── Basket.Infrastructure/      данни и инфраструктура
│   │   ├── Data/                   AppDbContext: схемата от т. 5.1
│   │   └── StaticData/             osm-brands.json и класификаторите
│   └── Basket.Api/                 представяне
│       ├── Controllers/            адресите от т. 4.2.2 (засега връщат 501)
│       └── wwwroot/                клиентът (PWA, т. 4.1.6)
├── tests/Basket.Tests/             тестовете
├── certs/                          сертификатът за порт 8443 (не се качва)
├── .github/workflows/ci.yml        build и тестове при всеки pull request
├── Dockerfile, docker-compose.yml, docker-compose.dev.yml
├── .env.example                    паролите (копира се като .env, който не се качва)
└── OptimalnaKolichka.slnx
```

## Модули и папки

| Модул | Изисквания | Папки и файлове |
|---|---|---|
| Внос на цените и история | FR-01 до FR-04, NFR-02, NFR-03 | `Infrastructure/Import/`, `StatusController` |
| Локации и кандидат-магазини | FR-05, FR-06 | `Infrastructure/Geo/`, `GeoController`, `StoresController` |
| Търсене и съпоставяне | FR-07 до FR-10 | `Domain/Matching/`, `ProductsController` |
| Списъци | FR-11 до FR-13 | `Infrastructure/Lists/`, `ListsController` |
| Оптимизатор на кошницата | FR-14 до FR-20, NFR-01 | `Domain/Optimization/`, `Domain/Snapshot/`, `BasketController`, `StatusController` (стойностите по подразбиране) |
| Промоции и история на цената | FR-21 до FR-25 | `Domain/Promotions/`, `ProductsController` (история) |
| Вход и роли | FR-26 | `AuthController` |
| Администрация | FR-27 | `AdminController` |
| Клиент | NFR-06 | `Api/wwwroot/` |

## Пускане

Нужни са .NET 10 SDK и Docker Desktop.

```bash
cp .env.example .env                 # и попълнете паролите
dotnet build                         # билдва всичко
dotnet test                          # пуска тестовете
docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d basket-db   # само базата, за разработка
dotnet run --project src/Basket.Api  # приложението локално
docker compose up --build            # всичко в Docker на http://localhost:8080
```

Тестовата верига („Тестова верига“, продуктите започват с „ТЕСТ“) показва СЦ-4 и граничните случаи на промоциите. Зарежда се веднъж при пускане, когато `TestData__SeedTestChain=true`: в `docker-compose.yml` е включена, а при `dotnet run` се задава в средата. Не участва в оптимизацията, кандидат-магазините, проверката за пълнота и датата на цените.

## Правила за работа

Правилата са от архитектурния проект, версия 1.1.

1. Задачите са в GitHub Issues и Projects; всяка задача посочва изискването, което изпълнява, и всяка промяна е свързана със задача (т. 6, т. 8.3; т. 2.2, Таблица 2).
2. Промените влизат през pull request; GitHub Actions пуска build и всички тестове при всеки pull request (т. 2.2, Таблица 2; т. 6).
3. Промяна в схемата (`AppDbContext`) винаги идва с EF Core миграция; схемата идва само от миграциите (т. 2.2, Таблица 2; т. 6).
4. Всеки модул се разработва и тества отделно: модулите знаят един за друг само чрез интерфейсите от т. 4.2.1, а при тестване съседите се заменят с Moq (т. 1.2, т. 3.2, т. 4.2.1).

## Къмити

Кой какво е направил се вижда от авторството на къмитите. Преди първия къмит всеки задава името и имейла си от GitHub:

```bash
git config --global user.name "Име Фамилия"
git config --global user.email "имейлът@от-github.com"
```

Форматът е като на досегашните къмити: номерът на задачата и кратко описание на английски в повелително наклонение.

```
#12 Add Haversine distance with 1.3 detour factor
#15 Parse quantity and unit from product name
#24 Implement exact basket optimization with pruning
```

- един къмит е една логическа промяна;
- заглавието е до 72 знака;
- ако е нужно обяснение защо, то е на третия ред, след празен ред;
- преди всеки къмит `dotnet build` и `dotnet test` минават.
