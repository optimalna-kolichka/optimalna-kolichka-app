# REST API (т. 4.2.2, Таблица 4 от архитектурния проект, версия 1.1)

Всички отговори са JSON в UTF-8. Грешките са ProblemDetails (RFC 7807) с допълнително поле `errorCode`.
Без нужния вход се връща 401, а без нужната роля 403.

| Метод и адрес | Достъп | Вход | Отговор (200) | Грешки |
|---|---|---|---|---|
| `GET /api/status` | Всички | – | `{ pricesDate, isStale, lastImportStatus, staleChains }` | – |
| `GET /api/settings/defaults` | Всички | – | `{ radiusKm, k, mode, consumptionL100, fuelPriceEur, maxTourKm }` | – |
| `GET /api/geocode` | Всички (до 10 заявки/мин) | `?q=` адрес, квартал или населено място | `{ lat, lon, displayName }` | 404 ненамерен адрес; 429 твърде много заявки; 503 недостъпен Nominatim |
| `GET /api/stores` | Всички | `?lat&lon&radiusKm` | `[ { id, chain, address, lat, lon } ]` | 400 радиус извън [0,5; 20] |
| `GET /api/products` | Всички | `?q&category&lat?&lon?&radiusKm?` (без координати: 50-те най-евтини оферти на продукт; най-много 50 продукта, първо тези в най-много вериги) | `[ { productId (CanonicalId), name, unit, offers: [ { chainProductId, storeId, chain, lat, lon, price, promoPrice, unitPrice (null при неразпознато количество), promoClass, isTestData } ] } ]` | 400 празно q и липсваща категория |
| `GET /api/chain-products/{id}/history` (`{id}` = ChainProductId) | Всички | `?storeId&days` (по подразбиране 60, от 7 до 120) | `{ points: [ { day, price, promoPrice } ], promoStart, p30, delta, h, promoClass, inflatedPeriods: [ { from, to } ], anomalies: [ day ], isTestData }` | 400 `INVALID_STORE` без storeId, `INVALID_DAYS` извън [7; 120]; 404 `PRODUCT_NOT_FOUND` непознат продукт или обект от друга верига |
| `POST /api/basket/optimize` | Вход; при `listId` собственик или член | `{ listId? \| items[], origin: { lat, lon }, radiusKm?, k?, mode?, consumptionL100?, fuelPriceEur?, maxTourKm? }` (липсващите стойности са от `/api/settings/defaults`) | `{ candidates, stores (по реда на посещение, с адрес и координати), lines (цена за опаковка, единична цена, брой опаковки, сума, promoClass), basketPrice, tourKm, fuelCost, totalCost, bestSingleStore?, savings?, pricesDate }` | 400 невалидни параметри; 404 чужд или несъществуващ списък; 422 с `errorCode` и подробности |
| `GET, POST /api/lists`; `GET, PUT, DELETE /api/lists/{id}` | Вход; собственик или член | PUT: `{ name, items, version }` | `{ id, name, items, members, version }` | 400 невалидни позиции; 404 без право; 409 `{ current }`; 403 DELETE от член |
| `POST /api/lists/{id}/members`; `DELETE /api/lists/{id}/members/{userId}` | Собственик (DELETE: собственикът или самият член) | `{ userName }` | `{ members }` | 403 член, който не е собственик; 404 чужд списък или непознат потребител |
| `GET /api/auth/me` | Всички | – | `{ isAuthenticated, userId, userName, isAdmin }` (за гост: `false, null, null, false`; без кеширане) | – |
| `POST /api/auth/register`, `/login`, `/logout` | Всички (login: до 5 опита/мин) | register: `{ userName, email, password }`; login: `{ userName, password }`; logout: – | 204 и cookie на сесията | 400 слаба парола или зает потребител; 401 грешен вход; 429 |
| `/api/admin/*` | Роля Admin | `GET imports?from&to`; `GET match-reviews?status` (до 200 двойки, най-сходните първи: `[ { id, sim, status, a, b } ]`, като `a` и `b` са `{ chainProductId, name, chain, qty, unit }`); `POST match-reviews/{id}` с `{ confirm }` → `{ status }`; `GET stores?geoStatus`; `PUT settings/fuel-price` | Отчет за вноса, опашка, обекти без координати, настройка | 400 невалидна стойност; 409 обединяването е невъзможно (с причината) |

## История на цената

`GET /api/chain-products/{id}/history` връща само наблюдаваните дни: ден, в който веригата не е внесена или продуктът не се предлага, няма точка (FR-23). Историята свършва с последния внесен ден на веригата. Оценката (`promoStart`, `p30`, `delta`, `h`, `promoClass`) е за този ден и е `null`, ако тогава продуктът не е в промоция; при „недостатъчно данни“ има само `promoStart` и `promoClass`. `delta` е дроб, както в `PromoAssessments` (−0,04 е −4%). `inflatedPeriods` са само при „надута“, а `anomalies` са дните от показания период с необичаен скок (FR-24).

## Позиции в списъците

При `PUT /api/lists/{id}` позициите съдържат `{ canonicalId, chainProductId, anyEquivalent, qty }`. За конкретен продукт `qty` е брой цели опаковки; за общ продукт е количество в кг, л или бр. При четене на списък и `409 current` позициите допълнително съдържат незадължителни `productName`, `unit`, `groupId`, `chainName`, получени от каталога. Тези полета са само за показване и не се използват при запис. След промяна на членство клиентът прочита отново списъка и неговата версия.

## Отговор 422 при невъзможна кошница

`errorCode` е `PRODUCT_UNAVAILABLE`, `STORE_LIMIT_EXCEEDED` или `TOUR_LIMIT_EXCEEDED`, с подробностите от `BasketDiagnostics`:

- **PRODUCT_UNAVAILABLE:** масив `products` (`itemIndex` от 1, `productName`, `nearestStore` или `null`, `notSelected`), `minRadiusKm` и в Режим Б `minMaxTourKm`, или вместо него `minStores` / `moreThanThree`. Минималните стойности липсват, когато някоя позиция не се предлага никъде.
- **STORE_LIMIT_EXCEEDED:** `minStores` (2 или 3) или `moreThanThree`.
- **TOUR_LIMIT_EXCEEDED:** `minMaxTourKm`.
- Всяка минимална стойност може да има отметка `outOfRange`.

Пример (СЦ-3: Режим Б, R = 1 км, D_max = 1 км, продуктът е само в обект на 1,7 км):

```http
HTTP/1.1 422 Unprocessable Entity
Content-Type: application/problem+json

{
  "title": "Кошницата не може да бъде изпълнена",
  "status": 422,
  "errorCode": "PRODUCT_UNAVAILABLE",
  "products": [ { "itemIndex": 1, "productName": "…",
    "nearestStore": { "storeId": 311, "chain": "…", "address": "…", "distanceKm": 1.7 } } ],
  "minMaxTourKm": 3.5,
  "minRadiusKm": 2.0
}
```

## Полета в `/api/status`

`pricesDate` е последният внесен ден; `isStale` е `true`, когато той е по-ранен от предходния ден; `lastImportStatus` е `Success`, `Incomplete`, `Failed` или `Pending`; `staleChains` е броят на веригите с по-стари цени (FR-03).
