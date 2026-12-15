# REZ-101: Tygodniowa liczba rezerwacji sal (plan zweryfikowany z kodem, bez LSP)

Status: szkic zweryfikowany z kodem 2026-12-15; dwie decyzje czekają na uczestnika (sekcja „Sprzeczności do rozstrzygnięcia”).
Bazuje na `.plans/REZ-101.md`, którego nie zmieniam. Weryfikację zrobiłem przez czytanie kodu i dekompilację `api/lib/Rezerwo.Finance.Weeks.dll` (`ilspycmd`), bez LSP.

Zwracaj licznik tygodniowych rezerwacji jako liczbę całkowitą dla każdej sali z `GET /rooms`. Nazwa pola czeka na decyzję, patrz S2; poniżej roboczo `weekly_booking_count`.
Użyj typu `Room` dla tej trasy. `Room` jest używany wyłącznie w `RoomsController.List` (`api/src/Rezerwo.Api/Rooms/RoomsController.cs:14`, `:35`), więc dodanie pola nie zmienia innych tras. `AdminRoomsController` zwraca `{ id }` albo `NoContent`.
Zachowaj aktywne sale bez pasujących rezerwacji. Zwracaj dla nich zero.
Zachowaj filtr biura i filtr wyposażenia bez rozróżniania wielkości liter (`RoomsController.cs:21`, `:31-34`).
Nie zmieniaj odpowiedzi administracyjnych, odpowiedzi o dostępności ani innych tras.
Interfejs użytkownika, wykresy i eksporty są poza zakresem.

## Reguła tygodnia

Pobierz bieżący czas z `TimeProvider`. Jest zarejestrowany w `Program.cs:10`, a w testach podmienia go `ApiFactory.Clock`.
Wyznacz bieżący tydzień osobno w strefie czasowej każdego biura (`offices.time_zone`: `Europe/Warsaw`, `Europe/Lisbon`).
Tydzień biura zaczyna się w poniedziałek o 06:00 czasu lokalnego biura i kończy przed 06:00 czasu lokalnego w następny poniedziałek.
Zlicz potwierdzone rezerwacje (`status = 'confirmed'`), których `starts_at_utc` przypada od początku tygodnia włącznie do końca tygodnia wyłącznie.

Źródło: OpenWiki `workshop`, strona `openwiki/week-policy.md`, sekcja `finance-week`. Zgodnie z `AGENTS.md` („Week policy”) to jedyne źródło polityki tygodnia. Inną definicję ma `../rezerwo-reports`, patrz S1.

Granice tygodnia z 23.11.2026 w UTC:

| Biuro | Strefa | Początek (włącznie) | Koniec (wyłącznie) |
|---|---|---|---|
| Warszawa | `Europe/Warsaw` (CET, UTC+1) | `2026-11-23T05:00:00Z` | `2026-11-30T05:00:00Z` |
| Lizbona | `Europe/Lisbon` (WET, UTC+0) | `2026-11-23T06:00:00Z` | `2026-11-30T06:00:00Z` |

## Wyniki weryfikacji kroków z `.plans/REZ-101.md`

| Krok w oryginale | Werdykt | Uzasadnienie w kodzie |
|---|---|---|
| 1. `TimeProvider` | OK | Singleton w `Program.cs:10`. `RoomsController` dziś go nie wstrzykuje (`RoomsController.cs:11`, tylko `Db`). |
| 2. Strefa biura przez `RoomRow` | OK, z uwagą | `RoomRow` to `file sealed record` z konstruktorem pozycyjnym (`RoomsController.cs:78-86`). Dapper mapuje kolumny po nazwach parametrów, więc trzeba dodać `JOIN offices`, kolumnę `o.time_zone` i parametr `string time_zone`. Kolumny w `SELECT` zostają bez prefiksu tabeli albo dostają aliasy zgodne z nazwami parametrów. |
| 2. `FinanceWeek.LocalDay` zwraca `DateTime` w UTC | **Błąd** | Zwraca `DateOnly`: lokalną datę `instant` w strefie `zone`. |
| 3. Granice bez dodatkowego przeliczania strefy | **Błąd** | `FinanceWeek.Bounds(DateOnly, TimeZoneInfo)` zwraca `(DateTime, DateTime)` w czasie lokalnym (`Kind = Unspecified`): poniedziałek 06:00 i `+7 dni`. `zone` służy tylko do `ThrowIfNull`. Bez `ConvertTimeToUtc` granice są przesunięte o offset biura. |
| — | **Luka** | `Bounds(LocalDay(now))` w poniedziałek przed 06:00 zwraca tydzień, który jeszcze się nie zaczął. |
| 4. Liczenie po `starts_at_utc` | OK, z uwagą | `starts_at_utc` to `TEXT` (`api/db/migrations/001_init.up.sql`). Kod porównuje go w SQL z parametrami `DateTime` UTC, np. `Availability` (`RoomsController.cs:63-72`) i `BookingService.cs:48-52`. Granice przekazuj jako `DateTime` z `Kind = Utc` (`.UtcDateTime`), a nie jako ręcznie sformatowane ISO stringi, bo inaczej porównanie tekstowe może się rozjechać z formatem zapisu. |
| 5. Sale bez rezerwacji = 0 | OK | Dziś `List` zwraca tylko aktywne sale (`is_active=1`). Licznik dołączaj tak, by brak wiersza dawał 0. |
| 6. Mapowanie na `Room` | OK | Serializacja zachowuje nazwy w snake_case: domyślna polityka camelCase zmienia tylko pierwszą literę, więc `weekly_booking_count` zostaje bez zmian. Tak samo działa `office_id` w `HttpSmokeTests`. |
| — | **Pułapka** | `Rooms/OccupancyWindow.ForOffice` (`OccupancyWindow.cs:5-12`) liczy tydzień od poniedziałku 00:00. Nie używaj go do REZ-101 i nie zmieniaj go, bo ma własny test `OccupancyWindowTests`. |

## Kroki implementacji (poprawione)

1. Wstrzyknij `TimeProvider` do `RoomsController` (`RoomsController(Db db, TimeProvider time)`) i pobierz `now = time.GetUtcNow()`.
2. Rozszerz zapytanie w `List` o `JOIN offices o ON o.id = rooms.office_id` i kolumnę `o.time_zone`. Dodaj `string time_zone` do `RoomRow`. Filtry `officeId`, `is_active=1` i `equipment` zostają bez zmian.
3. Dla każdej różnej strefy wśród zwróconych sal utwórz `TimeZoneInfo.FindSystemTimeZoneById(time_zone)`, tak jak w `Availability`.
4. Wyznacz lokalny dzień: `var day = FinanceWeek.LocalDay(now, zone);` (`DateOnly`).
5. Pobierz lokalne granice: `var (localStart, localEnd) = FinanceWeek.Bounds(day, zone);`.
6. Przelicz obie granice osobno: `start = TimeZoneInfo.ConvertTimeToUtc(localStart, zone)`, `end = TimeZoneInfo.ConvertTimeToUtc(localEnd, zone)`. Nie dodawaj 7 dni w UTC, bo tydzień ze zmianą czasu trwa 167 albo 169 godzin.
7. Jeśli `now < start`, czyli poniedziałek przed 06:00 lokalnie, powtórz kroki 5–6 dla `day.AddDays(-7)`.
8. Policz rezerwacje dla sal każdego biura jednym zapytaniem na biuro (biura są dwa):
   `SELECT room_id, COUNT(*) FROM bookings b JOIN rooms r ON r.id = b.room_id WHERE r.office_id = @officeId AND b.status = 'confirmed' AND b.starts_at_utc >= @start AND b.starts_at_utc < @end GROUP BY room_id`.
   Granice przekazuj jako `DateTime` UTC (`start.UtcDateTime` przy `DateTimeOffset`). Warunek dotyczy tylko `starts_at_utc`, więc rezerwacja zaczęta przed tygodniem i na niego nachodząca nie jest liczona.
9. Zbierz wyniki w słownik `room_id → count` i przy mapowaniu na `Room` użyj `GetValueOrDefault(id)`, co daje 0 dla sal bez rezerwacji.
10. Dodaj `int weekly_booking_count` jako ostatni parametr `Room` w `RoomModels.cs` i przekaż go w `RoomsController.List`.
11. Zaktualizuj `../rezerwo-e2e/tests/api-rooms.spec.ts`. Test sprawdza **dokładny** zestaw pól `GET /rooms` (linie 14–22) i po zmianie przestanie przechodzić. To zamierzona zmiana kontraktu, a nie ukrywanie regresji, więc dopisz nowe pole do oczekiwanej listy.
12. Uruchom `./check.sh api`.

## Kryteria akceptacji (poprawione)

- Użyj `ApiFactory` z izolowaną bazą SQLite (`ApiFactory.cs:11-14`).
- **Kolejność w teście:** najpierw uruchom hosta (`app.CreateClient()`), dopiero potem `app.Clock.AdjustTime(...)`. `SeedAsync` (`SqliteExtensions.cs`) wywołuje się przy starcie hosta i używa bieżącego zegara. Przy zegarze z 2026-12-01T09:00Z nie seeduje niczego w tygodniu 23–30.11: historyczne rezerwacje przypadają na 1–14.11, `MKT Bzura` na 17–20.11 w nieaktywnej sali 6, a nadchodzące od 2.12. Gdyby zegar przestawić przed startem, seed doda 16 nadchodzących rezerwacji w salach 1–5 w dniach 26–29.11 i zafałszuje liczniki.
- Ustaw zegar przez `Clock.AdjustTime` na chwilę wcześniejszą niż domyślna data fabryki (`2026-12-01T09:00:00Z`), np. `2026-11-25T12:00:00Z` (środa). `AdjustTime` pozwala cofnąć czas, a `SetUtcNow` nie.
- Wstaw rezerwacje testowe bezpośrednio do SQLite przez `app.Services.GetRequiredService<Db>().Open()` i Dappera. Żaden obecny test tego nie robi, więc to nowy wzorzec. Użyj istniejących `organizer_id` (1–12) i `cost_center_id` (1–4) z seeda, bo kolumny mają `REFERENCES`. Daty przekazuj jako `DateTime` UTC, tak jak `InsertBooking` w seedzie.
  - Bezpośredni zapis jest konieczny, bo granice wypadają o 06:00 lokalnie, poza godzinami 08:00–20:00 (złota reguła 3), a `POST /bookings` je odrzuci.
- Sprawdź odpowiedź HTTP jako `JsonElement`, bez nowego typu odpowiedzi C#, tak jak `HttpSmokeTests`.
- Granice: Warszawa `2026-11-23T05:00:00Z` (wliczona) i `2026-11-30T05:00:00Z` (niewliczona); Lizbona `2026-11-23T06:00:00Z` (wliczona) i `2026-11-30T06:00:00Z` (niewliczona).
- Dodaj rezerwację tuż przed początkiem tygodnia, np. Warszawa `04:59:59Z`, i sprawdź, że nie jest liczona.
- Rezerwacja, która tylko nachodzi na tydzień, bo zaczęła się przed nim, np. Warszawa `04:00Z–06:00Z`, jest wyłączona z licznika.
- Rezerwacja anulowana (`status = 'cancelled'`) nie jest wliczana.
- Sala aktywna bez pasujących rezerwacji jest na liście z licznikiem 0. Nieaktywna sala 6 (`Bzura`) nadal nie pojawia się na liście.
- Ten sam stały zegar daje różne granice dla Warszawy i Lizbony. Na przykład rezerwacja `2026-11-23T05:30:00Z` liczy się w Warszawie, ale nie w Lizbonie.
- Filtry `officeId` i `equipment` (np. `TABLICA`) nadal działają i zwracają liczniki.
- Tylko `GET /rooms` zwraca nowe pole.
- Sprawdź dokładne identyfikatory sal i ich liczniki.
- Opcjonalnie: przypadek poniedziałku przed 06:00, np. zegar `2026-11-30T04:30:00Z`, który dla Warszawy daje jeszcze tydzień 23–30.11.

## Sprzeczności do rozstrzygnięcia

**S1. Definicja tygodnia: OpenWiki a `rezerwo-reports`.**
- OpenWiki (`openwiki/week-policy.md#finance-week`): poniedziałek **06:00** → następny poniedziałek 06:00 lokalnie.
- `../rezerwo-reports/definicje.md` („Week”, „Bookings in a week”): poniedziałek **00:00** → koniec niedzieli lokalnie. Tak samo liczy `raport_tygodniowy.py` (`_week_bounds`, `time.min`) i `api/.../OccupancyWindow.cs`. Dokument stwierdza: „Other systems that show these same figures should give the same results”.
- Plan stosuje regułę z OpenWiki, bo `AGENTS.md` wskazuje ją jako jedyne źródło polityki tygodnia. Liczniki z API będą się jednak różnić od raportu dla rezerwacji z poniedziałku 00:00–06:00 lokalnie. Złota reguła 3 i tak zabrania rezerwacji przed 08:00, więc w realnych danych różnica powinna być zerowa, ale definicje pozostają sprzeczne.

**S2. Nazwa pola.**
- Plan: `weekly_booking_count`.
- `../rezerwo-reports/definicje.md` („Field name in other systems”): API i eksporty mają nazywać tę metrykę `bookings_in_week`.
- Ticket `tickets/REZ-101.md` nie podaje nazwy.
- Uwaga: jeśli zostaje reguła 06:00 z S1, to nazwanie pola `bookings_in_week` sugerowałoby tę samą metrykę co raport, choć definicja jest inna. Decyzje S1 i S2 warto podjąć razem.

## Lista zmian w plikach

- `api/src/Rezerwo.Api/Rooms/RoomsController.cs`: `TimeProvider` w konstruktorze, `JOIN offices` i `time_zone` w `RoomRow`, wyznaczanie granic (kroki 3–7), zapytanie liczące, mapowanie.
- `api/src/Rezerwo.Api/Rooms/RoomModels.cs`: nowe pole w `Room`.
- `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` (nowy): testy HTTP z kryteriów akceptacji.
- `../rezerwo-e2e/tests/api-rooms.spec.ts`: nowe pole na liście oczekiwanych pól.
- Bez zmian: `OccupancyWindow.cs`, `AdminRoomsController.cs`, `Availability`, migracje (schemat wystarcza, a indeks `ix_bookings_room_time` obejmuje `room_id, starts_at_utc`).
