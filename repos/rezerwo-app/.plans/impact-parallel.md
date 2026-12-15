# REZ-101: Wspólna mapa wpływu (analiza równoległa)

Status: 2026-12-15, tylko odczyt, bez zmian w kodzie.
Podstawa: `.plans/REZ-101-with-lsp.md`. Trzech podagentów pracowało równolegle, po jednym na repo. Żaden nie czytał wcześniejszej analizy wpływu.
Legenda: **U** to ustalenie z kodu albo uruchomienia. **P** to przypuszczenie, którego nie potwierdzono. Ścieżki są względne do `repos/`.

## Zmiana

`GET /rooms` zwraca nowe pole `weekly_booking_count`. Pole liczy potwierdzone rezerwacje (`starts_at_utc`) w tygodniu finansowym: od poniedziałku 06:00 czasu lokalnego biura do następnego poniedziałku 06:00. Zegar pochodzi z `TimeProvider`, a granice z `FinanceWeek.LocalDay` i `FinanceWeek.Bounds` (`api/lib/Rezerwo.Finance.Weeks.dll`). Raport tygodniowy i kilka miejsc w kodzie liczy tydzień od poniedziałku 00:00.

## Uruchomienia

| Repo | Co | Wynik |
|---|---|---|
| rezerwo-app | `./check.sh api` (dotnet SDK 10.0.400) | Build bez ostrzeżeń, 23/23 testów przechodzi. Stan sprzed zmiany. |
| rezerwo-app | testy web | Nie uruchomiono, brak `node_modules`. |
| rezerwo-e2e | `npx playwright test --list` | Nie uruchomiono, brak `node_modules`. |
| rezerwo-reports | `pytest` | Nie uruchomiono przez pytest. Python 3.9 nie importuje modułu (`str \| None`), a na 3.12 nie ma pytest. Funkcje `test_*` uruchomiono własnym runnerem w scratchpadzie: raz na obecnym kodzie, raz z symulacją granicy 06:00. |

## Mechanizm rozjazdu 00:00 i 06:00

1. **Wybór bieżącego tygodnia.** W poniedziałek 00:00–05:59 czasu lokalnego API pokazuje poprzedni tydzień, a raport już nowy. W UTC to okno trwa zimą dla Warszawy od niedzieli 23:00Z do poniedziałku 05:00Z, a dla Lizbony od poniedziałku 00:00Z do 06:00Z. To główny rozjazd przy poprawnych danych. (U, obliczenia `zoneinfo`)
2. **Przypisanie rezerwacji.** Rezerwacja, która zaczyna się w poniedziałek 00:00–05:59 lokalnie, trafia do innego tygodnia. `BookingService` (`outside_office_hours`) i złota reguła 3 (08:00–20:00) blokują takie rezerwacje w API. Dotyczy to więc tylko danych wstawionych bezpośrednio do bazy albo biur z `opens_at` przed 06:00. (U)
3. **Zmiana czasu.** Obie strony liczą granice lokalnie, a poniedziałek 06:00 nie wypada w luce ani w nakładce. Zmiana czasu nie dodaje rozjazdu. (U, obliczenia)

## rezerwo-app

### Miejsca wymagające zmian

| Plik | Symbol | Zależność/skutek | Wymaga zmiany? | Rodzaj |
|---|---|---|---|---|
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs:11` | konstruktor `RoomsController(Db db)` | Dochodzi `TimeProvider`, który jest już w DI (`Program.cs:10`). | tak | U |
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs:20-43` | `List` | Dziś `SELECT` jest bez `JOIN` i bez zależności od czasu. Po zmianie dochodzą `JOIN offices`, granice per biuro i zliczanie. Wynik zależy od zegara. | tak | U |
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs:78-86` | `file sealed record RoomRow` | Dapper mapuje go przez konstruktor. Trzeba dopisać `time_zone` i kwalifikować kolumny `r.`. | tak | U |
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `Room` | Dochodzi `int weekly_booking_count`. Jedyne `new Room(` jest w `RoomsController.cs:35`. | tak | U |
| `rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` | nowy plik | Test wymagany przez `AGENTS.md`. | tak | U |
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs` | nazwa w JSON | Nazwa `weekly_booking_count` przejdzie do JSON bez zmian, tak jak `is_active`. Nie sprawdzono tego testem. | – | P |

### Zależności bez zmian

| Plik | Symbol | Zależność/skutek | Wymaga zmiany? | Rodzaj |
|---|---|---|---|---|
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs:6, 47-75` | `using Rezerwo.Finance.Weeks`, `Availability` | Referencja do DLL już jest. `Availability` używa `LocalDay` i `FollowingMidnightUtc` dla doby, nie tygodnia. | nie | U |
| `rezerwo-app/api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs:13, 68-148` | `SeedAsync` | Daty seeda zależą od `now`. Przy domyślnym zegarze (`2026-12-01T09:00Z`) rezerwacje przypadają na 1–14.11, 17–20.11 (Bzura) i 2–6.12. Gdy zegar ustawiony na `2026-11-25T12:00Z` przed startem hosta, do testowanego tygodnia wpadną rezerwacje z 26–29.11. Rezerwacje z 30.11 (09:00Z) są już po granicy. | nie (wymaga właściwej kolejności w teście) | U |
| `rezerwo-app/api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs:151-182` | `InsertBooking` (private) | Metoda prywatna, więc test musi wstawiać rezerwacje własnym SQL z parametrami `DateTime` UTC. | nie | U |
| `rezerwo-app/api/src/Rezerwo.Api/Infrastructure/Db.cs:110-128` | `SqliteDateTimeOffsetHandler` | `DateTimeOffset` zapisuje się jako `UtcDateTime`, w tym samym formacie co seed. | nie | U |
| `rezerwo-app/api/db/migrations/001_init.up.sql:5-6` | `bookings`, `ix_bookings_room_time` | Indeks `(room_id, starts_at_utc)` obsłuży zliczanie. Brak `CHECK` na `status`. | nie | U |
| `rezerwo-app/api/tests/Rezerwo.Api.Tests/ApiFactory.cs:16-18` | `Clock` (`FakeTimeProvider`) | Dziś żaden test nie przestawia zegara po starcie hosta. | nie | U |
| `rezerwo-app/api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs:36` | `GetFromJsonAsync<JsonElement[]>` | Czyta tylko `id` i `name`, więc nowe pole nie zmieni wyniku. | nie | U |
| `rezerwo-app/api/src/Rezerwo.Api/Infrastructure/DevAuth/DevAuthenticationExtensions.cs:16-20` | autoryzacja | `RoomsController` nie ma `[Authorize]` ani polityki fallback, więc liczniki wszystkich biur widzi każdy. | do decyzji | U |
| `rezerwo-app/web/packages/api-client/src/index.ts:1, 48, 51-53, 76` | `Room`, `ApiRoom`, `mapRoom`, `getRooms` | `mapRoom` odrzuca nowe pole. Jedyni konsumenci to `AdminPage.tsx:20` i `BookingPage.tsx:50`. UI jest poza zakresem. | do decyzji (czy przygotować typ) | U |

### Inne definicje tygodnia w kodzie

| Plik | Symbol | Zależność/skutek | Wymaga zmiany? | Rodzaj |
|---|---|---|---|---|
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5-11` | `OccupancyWindow.ForOffice` | Tydzień od poniedziałku 00:00. Używa go tylko `OccupancyWindowTests.cs:13-14`, który utrwala północ. Łatwo go pomylić z nowym licznikiem. | do decyzji | U |
| `rezerwo-app/api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs:5-11` | `ForOffice` | Przyjmuje `DateOnly` i wyrównuje do poniedziałku, więc nie wyrazi granicy 06:00. Nieużywany. | nie | U |
| `rezerwo-app/api/src/Rezerwo.Api/Billing/BookingExportKey.cs:7-10` | `Build` | Tydzień ISO od 00:00. Nieużywany. | nie | U |
| `rezerwo-app/api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs:5` | `NextWeeklyOccurrence` | Dodaje 7 dni, nie wyznacza granic. Nieużywany. | nie | U |
| `rezerwo-app/web/apps/admin/components/occupancy-caption.ts:7-12` | `occupancyCaption` | Zakres pon–niedz po datach. Nieimportowany. | nie | U |
| `rezerwo-app/api/src/Rezerwo.Api/Bookings/BookingService.cs:31-33` | `defaultZone` | Strefa `Europe/Warsaw` na sztywno w regule wyprzedzenia. Poza zakresem. | nie | U |

## rezerwo-e2e

Projekt `api` istnieje tylko przy ustawionym `REZERWO_API_URL` (`playwright.config.ts:6, 23-25`). Bez tej zmiennej test kontraktu pomija się bez żadnego komunikatu. Projekty `booking` i `admin` działają na danych przykładowych (`apiMode`). Plików z `tests/fixtures/*` i `tests/support/*` nie importuje żaden spec (U).

| Plik | Symbol | Zależność/skutek | Wymaga zmiany? | Rodzaj |
|---|---|---|---|---|
| `rezerwo-e2e/tests/api-rooms.spec.ts:14-22` | `toEqual([...])` kluczy sali | Test sprawdza ścisły zestaw 7 kluczy. Nowe pole go złamie. Trzeba dopisać `"weekly_booking_count"` na końcu listy. Wartości licznika test nie sprawdza. | **tak** | U |
| `rezerwo-e2e/playwright.config.ts:23-25` | projekt `api` | Bez `REZERWO_API_URL` błąd z wiersza wyżej nie będzie widoczny. Nie sprawdzono, czy CI ustawia tę zmienną. | do decyzji | U / P (CI) |
| `rezerwo-e2e/tests/fixtures/occupancy-response.ts:1-9` | `bookings_in_week: 1` | Fixture nieużywany. Zakłada tydzień od 00:00. Dla chwili `2026-12-13T23:00Z` reguła 06:00 daje tydzień `12-07T05:00Z`–`12-14T05:00Z`, który obejmuje obie rezerwacje, więc wynik to 2. Nazwa pola różni się od planu. | do decyzji | U |
| `rezerwo-e2e/tests/fixtures/admin-kpi.json:2-7` | `nextGroupAt` | Fixture nieużywany. Przełączenie grupy przy regule 06:00 wypada o `2027-01-04T06:00+01:00`, nie o północy. Grupa wybrana dla `clock` się nie zmienia. Nie wiadomo, czy „P” oznacza tydzień finansowy. | do decyzji | U / P |
| `rezerwo-e2e/tests/support/booking-summary.ts:1-5` | `ledgerBucket` | Nieużywany. Przyjmuje samą datę, więc nie wyrazi granicy 06:00. | nie | U |
| `rezerwo-e2e/tests/fixtures/dashboard-calendar.ts` | `firstDayOfWeek`, `endDateInclusive` | Nieużywany. Model dzienny pon–niedz nie pokaże tygodnia od 06:00. | nie | U |
| `rezerwo-e2e/tests/fixtures/finance-csv.ts`, `recurring-booking.ts` | – | Nieużywane. Wynik bez zmian przy obu regułach. | nie | U |
| `rezerwo-e2e/tests/admin-rooms.spec.ts`, `booking.spec.ts` | scenariusze UI | Działają na mocku i nie mają licznika. | nie | U |

## rezerwo-reports

| Plik | Symbol | Zależność/skutek | Wymaga zmiany? | Rodzaj |
|---|---|---|---|---|
| `rezerwo-reports/definicje.md` | „Week”, „Bookings in a week” | Tydzień od poniedziałku 00:00. Inne systemy mają dawać te same wyniki, co jest sprzeczne z planem. | do decyzji | U |
| `rezerwo-reports/definicje.md` | „Field name in other systems” | Wymaga nazwy `bookings_in_week` w API i eksportach. Plan używa `weekly_booking_count`. | do decyzji | U |
| `rezerwo-reports/raport_tygodniowy.py:20-25` | `_week_bounds` | Granice tygodnia liczy od `time.min` (00:00). | do decyzji (opcja A) | U |
| `rezerwo-reports/raport_tygodniowy.py:48, 53, 63-65` | `rows_for_report` | Liczy tylko `is_active=1` i `confirmed` po `starts_at_utc`, tak jak plan. Nie cofa tygodnia przed 06:00. | do decyzji (opcja A) | U |
| `rezerwo-reports/raport_tygodniowy.py:72` | `rows_as_json` | Pole nazywa się `bookings_in_week`. | do decyzji (nazwa) | U |
| `rezerwo-reports/raport_tygodniowy.py:28, 39` | adnotacje `X \| None` | Wymagają Pythona 3.10+, a wersja nie jest nigdzie zapisana. | nie (poza REZ-101) | U |
| `rezerwo-reports/raport_tygodniowy.py` | `_utc` | Nie sprawdzono, czy `fromisoformat` parsuje format zapisu `Microsoft.Data.Sqlite`. | sprawdzić | P |
| `rezerwo-reports/README.md` | `--json`, `--tydzien` | Opisuje `bookings_in_week` i wybór tygodnia po dacie. | do decyzji | U |
| `rezerwo-reports/exports/finance_partition.py:4, 8` | `partition_key` | 7-dniowe okresy od `2025-01-06` liczone z daty, więc nie wyrazi granicy 06:00. Nazwa sugeruje tydzień finansowy. Używa go tylko test. | do decyzji | U |
| `rezerwo-reports/sql/manager_digest.sql`, `room_history.sql`, `office_utilization.sql` | tydzień od poniedziałku po dacie, `%W`, `date_trunc` | Wszystkie liczą tydzień od 00:00 po dacie. Odwołują się do tabel spoza migracji (`room_occupancy_day`, `booking_fact`). `office_utilization.sql` jest w dialekcie PostgreSQL. Żaden plik nie jest używany. | do decyzji / martwy kod | U |
| `rezerwo-reports/exports/rolling_activity.py`, `sql/data_freshness.sql` | okno kroczące 7 dni | Nie zależy od początku tygodnia. | nie | U |

## Istniejące testy, które zmienią wynik

| Test | Przy planie (tylko API) | Gdyby 06:00 objęło cały system | Rodzaj |
|---|---|---|---|
| `rezerwo-e2e/tests/api-rooms.spec.ts` | **FAIL** z powodu nowego pola, tylko gdy ustawiono `REZERWO_API_URL` | FAIL | U |
| `rezerwo-app/api/tests/.../OccupancyWindowTests.cs` | PASS | FAIL, jeśli ujednolicić `OccupancyWindow` | U / P |
| `rezerwo-reports/tests/test_raport.py::test_report_shows_new_week_at_0030_on_monday_office_time` | PASS | FAIL, l.54: oczekuje 2, wychodzi 1 | U (symulacja) |
| `rezerwo-reports/tests/test_raport.py::test_boundary_and_dst_week_end_are_local_boundaries` | PASS | FAIL, l.70: oczekuje 1, wychodzi 2. Część dotycząca zmiany czasu (l.75) też by nie przeszła, co obliczono bez wykonania. | U (symulacja) |
| `rezerwo-reports/tests/test_raport.py::test_json_export_uses_bookings_in_week` | PASS | PASS, ale utrwala nazwę `bookings_in_week` | U |
| `rezerwo-app/web/packages/api-client/src/index.test.ts:13-21` | Możliwy FAIL już dziś, niezależnie od REZ-101. `mapRoom` szuka nazwy biura po `raw.officeId`, a mock podaje tylko `office_id`. Testu nie uruchomiono. | – | P |
| `HttpSmokeTests` i pozostałe testy API | PASS | PASS | U |

## Luki w testach

**rezerwo-app (kryteria akceptacji planu):**
1. Brak przypadku dla poniedziałku 00:00–05:59 lokalnie (krok 4: cofnięcie o tydzień), np. zegar `2026-11-30T04:30Z`. Brak też pierwszej chwili nowego tygodnia (06:00 lokalnie).
2. Brak testu tygodnia ze zmianą czasu (167 i 169 h).
3. Brak przypadku, w którym lokalny dzień różni się od dnia UTC (niedziela wieczór i poniedziałek UTC).
4. Brak asercji ochronnej „wszystkie liczniki = 0 przed wstawieniem danych”. Bez niej zła kolejność seeda i zegara da mylący wynik.
5. Brak testu `GET /rooms` bez `X-User-Id` ani testu zakresu biur, który utrwaliłby decyzję o autoryzacji.
6. Brak testu nieznanej lub pustej `time_zone`. `FindSystemTimeZoneById` rzuci wtedy wyjątek i cała lista zwróci 500, a to nowa ścieżka awarii.
7. Brak testu połączonych filtrów `officeId` i `equipment` oraz nieistniejącego `officeId`.
8. Brak testu statusów innych niż `confirmed` i `cancelled`.

**rezerwo-e2e:**
9. Test sprawdza tylko obecność klucza, bez typu i wartości licznika, w tym zera.
10. Na żywym API nie da się ustawić zegara, więc wartości są niedeterministyczne. Sprawdzanie wartości zostaje w NUnit.
11. Brak testu, że `availability` i `/admin/rooms` się nie zmieniły.

**rezerwo-reports:**
12. Brak Lizbony w danych testowych, więc różnica stref nie jest sprawdzana.
13. Brak granicy 05:59:59 i 06:00 oraz wyboru tygodnia przed 06:00.
14. Brak testu jesiennej zmiany czasu.
15. Brak testu zgodności z API: ten sam zbiór danych, ten sam `now`, ta sama liczba.
16. Brak testów dla `sql/*` i `rolling_activity.py`.

**Wszystkie repo:**
17. Kryterium zgodności licznika z raportem z `tickets/REZ-100.md` nie ma żadnego testu.

## Sprzeczności i decyzje do podjęcia

1. **Reguła tygodnia.** Plan (OpenWiki) mówi o 06:00, a `definicje.md` o 00:00. REZ-100 wymaga zgodności licznika z raportem, a plan uznaje raporty za poza zakresem.
   - Opcja A: raport przechodzi na 06:00. Zmienia się `_week_bounds`, cofnięcie w `rows_for_report`, `definicje.md`, README i 2 testy.
   - Opcja B: API przechodzi na 00:00. Wtedy `FinanceWeek.Bounds` przestaje pasować i trzeba zmienić plan.
2. **Nazwa pola:** `weekly_booking_count` (plan) czy `bookings_in_week` (`definicje.md`, raport, fixture e2e)?
3. **Autoryzacja:** `GET /rooms` jest anonimowe i zwraca liczniki wszystkich biur. Ticket mówi o managerze „swojego biura”. Do decyzji.
4. **Statusy:** REZ-101 wyklucza tylko `cancelled`, a plan i raport liczą tylko `confirmed`. Czy rezerwacje oczekujące (REZ-100, Story 2) mają się liczyć?
5. **Martwy kod z tygodniem od 00:00** (`OccupancyWindow`, `OccupancyCacheKey`, `BookingExportKey`, `occupancyCaption`, fixture e2e, `sql/*`): oznaczyć lub zgłosić osobno, żeby nie zastąpił `FinanceWeek`?
6. **CI:** czy projekt e2e `api` jest uruchamiany (`REZERWO_API_URL`)? Bez tego jedyny test, który się zepsuje, nie zostanie wykryty automatycznie.
7. **Drobna nieścisłość w planie:** punkt 2 „Poprawek” wymienia rezerwacje seeda z 26–30.11, a do tygodnia wpadają faktycznie tylko te z 26–29.11. Wniosek planu pozostaje bez zmian.
