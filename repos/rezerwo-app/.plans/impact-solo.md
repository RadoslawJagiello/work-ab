# REZ-101: analiza wpływu (solo)

Podstawa: `.plans/REZ-101-with-lsp.md`, ticket `tickets/REZ-101.md`, epik `tickets/REZ-100.md`.
Analizę zrobiłem 2026-12-15 w jednym wątku, czytając kod trzech projektów w `repos/`.
Nie czytałem `REZ-101-impact.md` ani `impact-parallel.md`, żeby wynik był niezależny.
Nie uruchamiałem testów ani LSP. Reguły tygodnia z OpenWiki nie sprawdzałem, bo MCP nie jest podłączone. Przyjmuję ją tak, jak opisuje plan.

## TL;DR

1. **Blokujące: plan łamie regułę 9 z epiku REZ-100.** `GET /rooms` nie ma `[Authorize]` i nie ma polityki fallback, więc wywołać go może każdy, także pracownik i klient bez nagłówka. Aplikacja pracownika (`apps/booking`) woła tę trasę jako użytkownik 1 (`employee`). Reguła 9 mówi: „Liczniki i statystyki sali widzi tylko office manager biura, w którym jest sala, oraz administrator. Pracownik ich nie widzi. Dotyczy to także odczytu przez API.” Plan dodaje pole do odpowiedzi dla wszystkich. Test z kryteriów akceptacji (nagłówek `X-User-Id: 1`) i poprawka testu e2e (też `X-User-Id: 1`) utrwalają to naruszenie.
2. **Do decyzji przed merge: konflikt z `rezerwo-reports/definicje.md`.** Definicje wymagają nazwy pola `bookings_in_week` w API i eksportach oraz tygodnia od poniedziałku 00:00. Plan używa nazwy `weekly_booking_count` i tygodnia od poniedziałku 06:00 (OpenWiki `finance-week`). Epik odkłada zgodność liczb na później. Nazwa pola to jednak kontrakt i późniejsza zmiana nazwy będzie zmianą łamiącą.
3. **CI nie sprawdzi tej zmiany.** Rooms CI uruchamia tylko Vitest i Playwright dla `booking`/`admin`. Nie uruchamia `dotnet test`, a projekt `api` w Playwright wymaga `REZERWO_API_URL`, którego w CI nie ma. Nowe testy NUnit i poprawka `api-rooms.spec.ts` zostaną zweryfikowane tylko lokalnie.
4. **Najbardziej podatna gałąź kodu nie ma testu w kryteriach.** Chodzi o cofnięcie o tydzień w poniedziałek przed 06:00 (krok 4). Brakuje też testów dla tygodnia ze zmianą czasu i dla niedzieli.
5. Poza tym plan jest zgodny z kodem. Na `rezerwo-app/web` zmiana nie wpływa (mapper odrzuca nieznane pola). `rezerwo-reports` nie wymaga zmian w kodzie.

## Mapa zależności

```
rezerwo-app/api  GET /rooms (RoomsController.List → Room)
 ├─ rezerwo-app/web/packages/api-client  getRooms() → mapRoom()        [konsument runtime]
 │    ├─ apps/booking  (pracownik, X-User-Id=1)                        [reguła 9!]
 │    └─ apps/admin    (panel managera, też X-User-Id=1 domyślnie)
 ├─ rezerwo-e2e/tests/api-rooms.spec.ts  dokładny zestaw kluczy        [kontrakt, łamie się]
 └─ (brak zależności kodu) rezerwo-reports  czyta SQLite bezpośrednio  [zależność biznesowa: definicje.md]
```

Biblioteka `api/lib/Rezerwo.Finance.Weeks.dll` (`FinanceWeek`) jest już używana przez `Availability`. Nowa referencja nie jest potrzebna.

## rezerwo-app

### API: miejsca zmian (zgodne z planem)

| Plik | Zmiana | Uwagi z kodu |
|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11` | `RoomsController(Db db, TimeProvider time)` | `TimeProvider` jest singletonem w DI (`Program.cs:10`). `ApiFactory` go podmienia. |
| `RoomsController.cs:20-24` | `JOIN offices`, kwalifikacja kolumn, `o.time_zone` | Bez kwalifikacji `id` i `name` są niejednoznaczne, bo `offices` też ma `name`. |
| `RoomsController.cs:78-86` | `string time_zone` na końcu `RoomRow` | Dapper mapuje rekord pozycyjny przez konstruktor. Kolejność i nazwy muszą się zgadzać. |
| `RoomsController.cs` (nowe) | granice dla każdego biura i zliczanie | Patrz uwagi niżej. |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `int weekly_booking_count` w `Room` | Tylko `RoomsController.List` używa `Room` (potwierdzone grepem). `Office` i `RoomRequest` bez zmian. |
| `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` | nowy plik | Patrz „Luki w testach”. |

Uwagi implementacyjne, których plan nie omawia albo omawia za słabo:

- **Autoryzacja (reguła 9).** Potrzebna jest decyzja produktowa (patrz „Decyzje”). W `RoomsController.cs:3` jest już nieużywany `using Microsoft.AspNetCore.Authorization;`. Wzorzec sprawdzania biura jest w `AdminRoomsController.AllowedOffice` (`AdminRoomsController.cs:64-67`): rola `admin` albo claim `office_id`. Claimy ustawia `DevAuthenticationHandler.cs:36-39`. Bez nagłówka uwierzytelnianie kończy się `Fail`, ale trasa bez `[Authorize]` i tak odpowiada.
- **Rozbieżność „anulowane nie są liczone” i `status='confirmed'`.** Dziś w kodzie istnieją tylko statusy `confirmed` i `cancelled` (`api-client` `Booking.status`, `BillingService`), więc oba warunki dają ten sam wynik. Story 2 epiku wprowadzi rezerwacje „czekające na akceptację”. Wtedy ticket (wyklucz tylko anulowane) i plan oraz `definicje.md` (licz tylko potwierdzone) się rozjadą. Warto zapisać decyzję teraz.
- **Kolejność filtra i zliczania.** Filtr wyposażenia działa w pamięci, już po pobraniu sal. Jeśli liczniki są liczone dla każdego biura przed filtrem, zapytanie liczy też sale odrzucone później. To jest poprawne, tylko zbędne. Prościej: najpierw przefiltruj, potem licz dla `room_id IN @ids`.
- **Mapowanie `COUNT(*)`.** SQLite zwraca `Int64`. `Db` rejestruje `SqliteInt32Handler` (`Db.cs:15,131-138`), więc mapowanie na `int` prawdopodobnie zadziała. Nie sprawdzałem tego jednak dla krotki `(int, int)`. Najbezpieczniej mapować na `long` albo na mały rekord i rzutować jawnie.
- **Format `DateTime` w SQLite.** Plan słusznie zaleca jeden mechanizm zapisu i porównania. Według mojej wiedzy o `Microsoft.Data.Sqlite` `DateTime` zapisuje się jako `yyyy-MM-dd HH:mm:ss.FFFFFFF`, ze spacją i bez `Z`. Nie zweryfikowałem tego w tej sesji. Skutek: literały w stylu `2026-11-23T05:00:00Z` w danych porównywałyby się leksykograficznie błędnie (`'T' > ' '`). Testy w `rezerwo-reports` używają literałów z `T`, ale to osobna baza w pamięci. Na API nie wpływa.
- **Pułapki do ponownego użycia.** W API są już dwie inne definicje tygodnia. Nie należy ich używać w REZ-101:
  - `Rooms/OccupancyWindow.cs`: poniedziałek 00:00 lokalnie. Kod produkcyjny tego nie używa, jest tylko test `OccupancyWindowTests`.
  - `Maintenance/OccupancyCacheKey.cs`: kubełek tygodniowy od epoki 2025-01-06 po dacie lokalnej, czyli też od 00:00.
  Łatwo sięgnąć po `OccupancyWindow.ForOffice` zamiast `FinanceWeek`. Da to tydzień zgodny z raportem, ale niezgodny z planem.
- **Wymaganie 4 epiku (świeżość ≤ 1 min).** Plan nie dodaje cache, więc wymaganie jest spełnione. Nie dodawaj cache opartego o `OccupancyCacheKey`.
- `BookingService` używa stałej strefy `Europe/Warsaw` (`BookingService.cs:31`). Plan słusznie wyłącza to z zakresu.

### Web: wpływ

- `packages/api-client/src/index.ts:48-53`: `ApiRoom` i `mapRoom` przepisują tylko znane pola. Nowe pole zostanie odrzucone, więc UI i typ `Room` się nie zmieniają. **Zmiana nie jest wymagana w REZ-101.**
- `packages/api-client/src/index.test.ts:13-21`: mock nie ma nowego pola, a `toEqual` porównuje wynik mapowania, nie surowy JSON. Test przejdzie.
- Następne zadanie ze story 1 (panel managera) będzie wymagało zmian w `ApiRoom`, `Room`, `mapRoom` i `AdminPage.tsx:46` (kolumny tabeli) oraz w `e2e/admin-rooms.spec.ts:11-16`, który sprawdza dokładne nagłówki. Do zapamiętania na później.
- `apps/admin/components/occupancy-caption.ts` liczy podpis tygodnia od poniedziałku 00:00 do niedzieli. Gdy panel zacznie pokazywać licznik z API, podpis nie będzie pasował do tygodnia od 06:00. To ryzyko dla następnego zadania, nie dla REZ-101.
- Zgodnie z `../../AGENTS.md` nie analizowałem przygotowanych usterek frontendu (W5).

## rezerwo-e2e

| Plik | Wpływ | Działanie |
|---|---|---|
| `tests/api-rooms.spec.ts:13-23` | `toEqual` na posortowanych kluczach. Po dodaniu pola test nie przejdzie. | **Wymaga zmiany.** Plan dopisuje klucz po `"office_id"`. Sortowanie jest leksykograficzne, więc `weekly_booking_count` trafia na koniec. To się zgadza. |
| `tests/api-rooms.spec.ts:5` | test używa `X-User-Id: 1` (pracownik) | Jeśli wprowadzicie regułę 9, test **nie powinien** dostać nowego klucza. Potrzebne są dwa przypadki: pracownik (bez pola albo z `null`, zależnie od decyzji) oraz manager (7 lub 8) i admin (9) z polem. |
| `playwright.config.ts:24-26` | projekt `api` działa tylko z `REZERWO_API_URL` | CI tej zmiennej nie ustawia, więc test kontraktu jest w CI pomijany. |
| `tests/booking.spec.ts`, `tests/admin-rooms.spec.ts` | działają na danych przykładowych (`apiMode = "mock"`) | Bez wpływu. |
| `tests/fixtures/*`, `tests/support/booking-summary.ts` | nieużywane, nic ich nie importuje | Bez wpływu, ale to pułapki: `occupancy-response.ts` ma pole `bookings_in_week` i granicę `2026-12-13T23:00:00Z` (poniedziałek 00:00 w Warszawie). `admin-kpi.json` ma `nextGroupAt` o 00:00. `ledgerBucket` liczy poniedziałek po dacie UTC. Nie opieraj na nich nowych testów REZ-101. |

Zgodnie z `rezerwo-e2e/AGENTS.md` dokumentację w tym repozytorium piszemy po angielsku. Jeśli README opisze rozszerzony kontrakt, akapit „API contract” (`README.md`) trzeba zaktualizować po angielsku.

## rezerwo-reports

- **Kod: brak wpływu.** Raport czyta SQLite bezpośrednio (`raport_tygodniowy.py:43-54`). REZ-101 nie zmienia schematu ani nie dodaje migracji. Testy `pytest` używają własnego schematu w pamięci.
- **Biznes: konflikt definicji.**
  - `definicje.md` („Week”, „Bookings in a week”): poniedziałek 00:00 – koniec niedzieli w strefie biura, tylko potwierdzone, liczy się start. Testy to utrwalają: `test_report_shows_new_week_at_0030_on_monday_office_time`, `test_boundary_and_dst_week_end_are_local_boundaries`.
  - `definicje.md` („Field name in other systems”): API mają używać nazwy `bookings_in_week`.
  - Plan: tydzień od 06:00, pole `weekly_booking_count`.
  - Skutek: w poniedziałek między 00:00 a 06:00 czasu lokalnego API i raport przypiszą rezerwację do różnych tygodni. Seed i reguła 08:00–20:00 sprawiają, że przez API takich rezerwacji dziś nie da się utworzyć. Mogą jednak istnieć w danych historycznych lub importowanych. Różnica w nazwie pola istnieje zawsze.
  - Epik REZ-100 odkłada zgodność liczb na późniejsze zadanie, ale wskazuje `definicje.md` jako źródło definicji.
- Inne pliki z „tygodniem” to kolejne pułapki, których REZ-101 nie dotyka i nie powinien używać jako wzoru:
  - `sql/office_utilization.sql`: składnia PostgreSQL (`date_trunc`, `AT TIME ZONE`, `::date`) i tabela `booking_fact`, której nie ma w schemacie SQLite.
  - `sql/manager_digest.sql` i `sql/room_history.sql`: tabela `room_occupancy_day`, której nie ma w schemacie. `%W` to numer tygodnia od poniedziałku, zaczynający się od 00.
  - `sql/data_freshness.sql`: tabela `room_source`, której nie ma w schemacie. Okno kroczące 7 dni.
  - `exports/finance_partition.py`: okresy od epoki 2025-01-06. `exports/rolling_activity.py`: okno kroczące 7 dni.

## Luki w testach

Priorytety: P1 musi wejść do REZ-101, P2 warto dodać, P3 jest informacyjne.

| # | Pri. | Luka | Proponowany test |
|---|---|---|---|
| 1 | P1 | Brak testów reguły 9 | `WeeklyRoomCountTests`: pracownik `X-User-Id: 1` nie widzi licznika. Manager WAW (7) widzi liczniki sal biura 1, a dla sal biura 2 nie widzi ich, jeśli wywoła `/rooms` bez `officeId`. Admin (9) widzi wszystko. Wariant bez nagłówka. Kształt asercji zależy od decyzji D1. |
| 2 | P1 | Krok 4 (poniedziałek przed 06:00) nie ma testu | Zegar `2026-11-30T04:59:59Z` (Warszawa pon. 05:59) → tydzień 23–30.11. Zegar `2026-11-30T05:00:00Z` → tydzień 30.11–7.12. |
| 3 | P1 | Brak przypadku, w którym biura są w różnych tygodniach jednocześnie | Zegar `2026-11-30T05:30:00Z`: Warszawa (06:30) już w nowym tygodniu, Lizbona (05:30) jeszcze w poprzednim. Jeden request, dwa różne zakresy. To najmocniejszy test strefy „dla każdego biura”. |
| 4 | P2 | Brak testu tygodnia ze zmianą czasu | Tydzień 2026-03-23 → 2026-03-30: Warszawa `05:00Z` → `04:00Z` (167 h), Lizbona `06:00Z` → `05:00Z`. Tydzień 2026-10-19 → 2026-10-26: Warszawa `04:00Z` → `05:00Z` (169 h), Lizbona `05:00Z` → `06:00Z`. Wyliczone `zoneinfo`. Rezerwacja na `end - 1s` liczona, na `end` nie. To wyłapie błąd „+7 dni w UTC”. |
| 5 | P2 | Niedziela (`Bounds` cofa o 6 dni) | Zegar w niedzielę 29.11 → tydzień 23–30.11. |
| 6 | P2 | Test zależy od tego, że seed „przypadkiem” nie trafia w badany tydzień | Na początku testu sprawdź wprost, że wszystkie liczniki są 0. Ewentualnie usuń rezerwacje z seeda z `bookings`. Inaczej zmiana daty w `ApiFactory` albo w seedzie zepsuje test w nieczytelny sposób. |
| 7 | P2 | Kombinacja filtrów i biuro bez sal | `?officeId=1&equipment=TABLICA` → sale 1, 2, 3. `?officeId=999` → `[]` (brak wywołań `FindSystemTimeZoneById`). |
| 8 | P2 | „Availability się nie zmienia” sprawdza dziś tylko kod 200 (`HttpSmokeTests.cs:39-42`) | Asercja zestawu kluczy elementu odpowiedzi (`startsAtUtc`, `endsAtUtc`). |
| 9 | P1 | CI nie uruchamia `dotnet test` | Uruchom `./check.sh api` lokalnie i załącz wynik w PR. Ewentualnie zaproponuj prowadzącemu job .NET w Rooms CI. Instrukcje każą zmieniać tylko kod aplikacji, więc workflow zmienia się wyłącznie za zgodą. |
| 10 | P1 | CI pomija `api-rooms.spec.ts` | Uruchom lokalnie `REZERWO_API_URL=http://localhost:5078 npm test -- --project api` i opisz wynik w PR. |
| 11 | P3 | Brak testu zgodności API z raportem | Po rozstrzygnięciu D2: wspólny zestaw przypadków granicznych w obu repozytoriach albo test porównujący wynik API z `rows_for_report` na tej samej bazie. Story 1 planuje to później. |
| 12 | P3 | Rezerwacja zaczęta w tygodniu i kończąca się po nim | Zegar środa, rezerwacja niedziela 19:00 – pon. 07:00 następnego tygodnia (wstawiona do SQLite) → liczona, bo liczy się start. Plan pokrywa tylko przypadek odwrotny. |

Uwaga do kryteriów akceptacji: plan każe wysyłać `X-User-Id: 1`. Po wprowadzeniu reguły 9 testy liczników muszą używać managera (7 lub 8) albo admina (9), a użytkownik 1 służy do testu negatywnego.

## Decyzje do podjęcia przed implementacją

- **D1 (reguła 9). Jak ukryć licznik przed pracownikiem?** Warianty:
  - (a) pole nullowalne w `GET /rooms`, wypełniane tylko dla admina i managera biura sali. Zmiana jest najmniejsza, ale typ `Room` dostaje `int?`, a test e2e musi rozróżniać role.
  - (b) osobna trasa tylko dla managera i admina, np. `GET /admin/rooms` z `[Authorize(Roles = "office_manager,admin")]`. Kontrakt `GET /rooms` się nie zmienia i test e2e nie wymaga zmian. Plan mówi jednak „Użyj typu `Room` dla tej trasy”, więc to odstępstwo od planu.
  - (c) świadome odroczenie reguły 9 z wpisem w PR i ticketem. Niezalecane, bo epik wprost obejmuje odczyt przez API.
  Rekomendacja: (b) albo (a). Decyzja należy do właściciela zadania.
- **D2. Nazwa pola i definicja tygodnia: `weekly_booking_count` / 06:00 (OpenWiki) czy `bookings_in_week` / 00:00 (`definicje.md`)?** Źródła są sprzeczne. Plan opiera się na OpenWiki, którego w tej sesji nie weryfikowałem. Zalecam rozstrzygnąć nazwę pola teraz, bo jej późniejsza zmiana złamie kontrakt. Definicję tygodnia można uzgodnić w zadaniu „zgodność z raportem”, ale ryzyko trzeba opisać w PR.
- **D3. Status:** liczyć `status='confirmed'` czy `status<>'cancelled'`? Dziś wynik jest ten sam. Różnica pojawi się przy story 2.

## Podsumowanie zmian w plikach

| Repo | Plik | Czy wymaga zmiany |
|---|---|---|
| rezerwo-app | `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | Tak (plan) + autoryzacja (D1) |
| rezerwo-app | `api/src/Rezerwo.Api/Rooms/RoomModels.cs` | Tak (plan). Przy D1a pole `int?` |
| rezerwo-app | `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` | Nowy + luki 1–8, 12 |
| rezerwo-app | `web/packages/api-client/*`, `web/apps/*` | Nie (następne zadanie) |
| rezerwo-e2e | `tests/api-rooms.spec.ts` | Tak przy D1a i przy planie bez zmian. Nie przy D1b. Przy D1a rozdzielić na role. |
| rezerwo-e2e | `README.md` | Opcjonalnie (opis kontraktu, po angielsku) |
| rezerwo-reports | — | Nie (kod). Możliwa aktualizacja `definicje.md` po D2, w osobnym zadaniu |
| workshop | `.github/workflows/rooms-ci.yml` | Nie w ramach REZ-101 (tylko za zgodą). Luka opisana w #9–10 |
