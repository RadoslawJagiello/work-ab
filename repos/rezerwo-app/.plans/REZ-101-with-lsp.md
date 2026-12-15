# REZ-101: Tygodniowa liczba rezerwacji sal (plan zweryfikowany z kodem i LSP)

Status: szkic zweryfikowany z kodem 2026-12-15. Bazą jest `.plans/REZ-101.md` (commit `24dfcd3`) i `.plans/REZ-101-changes.md`.
Reguły tygodnia (OpenWiki `openwiki/week-policy.md#finance-week`) nie sprawdzałem ponownie. Przyjmuję ją bez zmian.

Zwracaj `weekly_booking_count` jako liczbę całkowitą dla każdej sali z `GET /rooms`.
Użyj typu `Room` dla tej trasy.
Zachowaj aktywne sale bez pasujących rezerwacji. Zwracaj dla nich zero.
Zachowaj filtr biura i filtr wyposażenia bez rozróżniania wielkości liter.
Nie zmieniaj odpowiedzi administracyjnych, odpowiedzi o dostępności ani innych tras.
Interfejs użytkownika, wykresy, eksporty i raporty w `../rezerwo-reports` są poza zakresem.

## Weryfikacja symboli (LSP i kod)

Symbole sprawdziłem przez `csharp-definition` w kontenerze `dotnet` (csharp-ls, `csharp/metadata`).
`Rezerwo.Finance.Weeks` jest dostępny tylko jako `api/lib/Rezerwo.Finance.Weeks.dll`, więc jego źródło pochodzi z dekompilacji przez LSP.

| Twierdzenie planu | Wynik | Dowód |
|---|---|---|
| `FinanceWeek.LocalDay(now, zone)` zwraca `DateOnly` | ✅ | `public static DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone)` => `DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime)` |
| `FinanceWeek.Bounds(day, zone)` zwraca lokalny poniedziałek 06:00 i +7 dni, `Kind = Unspecified`, a `zone` służy tylko do sprawdzenia `null` | ✅ | `public static (DateTime start, DateTime endExclusive) Bounds(DateOnly date, TimeZoneInfo zone)`: `ThrowIfNull(zone)`, `date.AddDays(-(dow+6)%7).ToDateTime(new TimeOnly(6,0))`, `item.AddDays(7)`. Dla niedzieli cofa się o 6 dni, dla poniedziałku o 0 dni. Krotka ma nazwane pola `start` i `endExclusive`. |
| Biblioteka ma też inne metody | ℹ️ | `FollowingMidnightUtc(DateOnly, TimeZoneInfo)` używa `Availability`. Nie dotyczy tego zadania. |
| `ApiFactory.Clock` udostępnia `AdjustTime` | ✅ | `Clock` ma typ `FakeTimeProvider` (`Microsoft.Extensions.TimeProvider.Testing` 9.10.0). LSP pokazuje `AdjustTime(DateTimeOffset)`, `SetUtcNow` i `Advance`. Żaden test jeszcze nie używa `AdjustTime`. |
| Domyślna data fabryki to `2026-12-01T09:00:00Z` | ✅ | `ApiFactory.cs:16-18` |
| `TimeProvider` jest w DI | ✅ | `Program.cs:10` rejestruje singleton. `ApiFactory` zastępuje go przez `Clock`. |
| `offices.time_zone` istnieje | ✅ | `001_init.up.sql:1`. Seed: biuro 1 Warszawa `Europe/Warsaw`, biuro 2 Lisboa `Europe/Lisbon`. |
| `RoomRow` można rozszerzyć | ✅ | To `file sealed record` pozycyjny w `RoomsController.cs:78`. Dapper mapuje go przez konstruktor, więc kolumny w `SELECT` muszą mieć te same nazwy i typy. |
| `Room` jest używany tylko przez `GET /rooms` | ✅ | Typ jest użyty tylko w `RoomsController.List`. `AdminRoomsController` zwraca `{ id }` lub `NoContent`. `Availability` zwraca `object`. Nowe pole w `Room` nie zmieni innych tras. |
| 2026-11-23 to poniedziałek, a 2026-11-25 to środa | ✅ | Daty sprawdzone systemowo. |
| Granice w UTC z tabeli | ✅ | W listopadzie Warszawa ma CET (UTC+1), więc 06:00 to `05:00Z`. Lizbona ma WET (UTC+0), więc 06:00 to `06:00Z`. |

## Poprawki względem oryginalnego planu

1. **Brakująca zmiana: test kontraktu w `../rezerwo-e2e`.** `rezerwo-e2e/tests/api-rooms.spec.ts` sprawdza dokładny posortowany zestaw kluczy sali przez `toEqual([...])`. Po dodaniu `weekly_booking_count` test przestanie przechodzić. Kontrakt zmienia się zgodnie z zadaniem, więc trzeba dopisać klucz do listy. Nie ukrywa to regresji.
2. **Kolejność seeda i zegara w teście.** `SeedAsync` uruchamia się przy pierwszym utworzeniu hosta (`CreateClient`) i używa bieżącego `Clock`. Gdy ustawisz `2026-11-25T12:00:00Z` przed startem hosta, seed doda przyszłe rezerwacje 26–30.11 (sale 1–5, Warszawa) do badanego tygodnia i zmieni liczniki. Najpierw utwórz klienta z domyślną datą, a potem wywołaj `Clock.AdjustTime(...)`. Wtedy rezerwacje z seeda przypadają na 1–14.11, 17–20.11 (nieaktywna sala 6) i 2–6.12, czyli poza tygodniem 23–30.11. Każda aktywna sala zaczyna od zera. `AdjustTime` pozwala cofnąć zegar. `SetUtcNow` na to nie pozwala.
3. **Format dat w SQLite.** Kolumny `starts_at_utc` mają typ `TEXT`. Kod zapisuje i porównuje daty przez parametry `DateTime` (UTC) przekazywane do Dapper i `Microsoft.Data.Sqlite`, np. `BookingService`, `SqliteExtensions.InsertBooking` i `Availability` (`.UtcDateTime`). Porównanie jest leksykograficzne. Parametry `@start` i `@end` przekazuj jako `DateTime` z `Kind = Utc`. W teście wstawiaj rezerwacje tym samym mechanizmem (`ExecuteAsync` z parametrem `DateTime`), a nie literałem tekstowym `'2026-11-23T05:00:00Z'`. Format literału może się różnić od formatu provideru, np. separatorem `T` zamiast spacji, i dać błędne porównanie. Dokładnego formatu zapisu provideru nie sprawdzałem w tej sesji. Z tego powodu używaj jednego mechanizmu.
4. **Zapytanie z `JOIN` wymaga kwalifikacji kolumn.** Po `JOIN offices o ON o.id=r.office_id` kolumna `id` jest niejednoznaczna. Użyj `r.id,r.office_id,r.name,...,o.time_zone` i dopisz `string time_zone` do `RoomRow` w tej samej kolejności.
5. **Krok 7 nie mówił, jak zliczać z różnymi granicami.** Każde biuro ma inne `@start` i `@end`, więc jedno zapytanie z jedną parą parametrów nie wystarczy. Proponuję pogrupować sale po `office_id` (ze strefą), wyznaczyć granice dla każdego biura i wykonać zapytanie zliczające dla każdego biura. Wynik zbierz w słowniku `room_id → count`, a brakujące sale mapuj na `0`. Przy dwóch biurach wystarczą dwa zapytania.
6. **Krok 5: porównanie lokalnego `now`.** Lokalny `now` to `TimeZoneInfo.ConvertTime(now, zone).DateTime`. Porównuj go z `start` z `Bounds`, bo obie wartości są lokalne i mają `Kind = Unspecified`. Nie porównuj lokalnego czasu z UTC.
7. **Krok 6: `ConvertTimeToUtc`** przyjmuje `DateTime` z `Kind = Unspecified` i zwraca `Kind = Utc`. Godzina 06:00 w poniedziałek nie wypada w luce ani nakładce zmiany czasu w Europie, bo zmiany są w niedzielę. Wywołanie nie zgłosi więc wyjątku dla tych stref.

## Kroki implementacji (poprawione)

1. Zmień konstruktor na `RoomsController(Db db, TimeProvider time)` i pobierz `var now = time.GetUtcNow();`.
2. W `List` zmień zapytanie na `SELECT r.id,r.office_id,r.name,r.capacity,r.hourly_rate_minor,r.equipment,r.is_active,o.time_zone FROM rooms r JOIN offices o ON o.id=r.office_id WHERE (@officeId IS NULL OR r.office_id=@officeId) AND r.is_active=1`. Dodaj `string time_zone` na końcu `RoomRow`.
3. Dla każdej strefy lub biura wywołaj `TimeZoneInfo.FindSystemTimeZoneById(time_zone)`, tak jak `Availability`. Potem wywołaj `var day = FinanceWeek.LocalDay(now, zone);` i `var (start, end) = FinanceWeek.Bounds(day, zone);`.
4. Jeśli `TimeZoneInfo.ConvertTime(now, zone).DateTime < start`, użyj `FinanceWeek.Bounds(day.AddDays(-7), zone)`.
5. Przelicz granice na UTC: `TimeZoneInfo.ConvertTimeToUtc(start, zone)` i `TimeZoneInfo.ConvertTimeToUtc(end, zone)`. Nie dodawaj 7 dni w UTC, bo przy zmianie czasu tydzień ma 167 albo 169 h.
6. Dla każdego biura wykonaj `SELECT room_id, COUNT(*) FROM bookings b JOIN rooms r ON r.id=b.room_id WHERE r.office_id=@officeId AND b.status='confirmed' AND b.starts_at_utc >= @start AND b.starts_at_utc < @end GROUP BY room_id` z `@start` i `@end` jako `DateTime` UTC. Możesz też użyć `room_id IN @ids`.
7. Zostaw filtr wyposażenia w pamięci bez zmian (`StringComparer.OrdinalIgnoreCase`).
8. Dodaj `int weekly_booking_count` jako ostatni parametr `Room` w `RoomModels.cs`. Mapuj go przez `counts.GetValueOrDefault(r.r.id)`. Domyślna polityka nazw JSON zachowa nazwę `weekly_booking_count`, tak jak `is_active`.
9. Zaktualizuj `../rezerwo-e2e/tests/api-rooms.spec.ts`: dodaj `"weekly_booking_count"` do posortowanej listy kluczy, na końcu, po `"office_id"`.

## Kryteria akceptacji

- Test w NUnit (`[TestFixture]`, jak w `HttpSmokeTests`) używa `new ApiFactory()`. Każda instancja ma osobny plik SQLite. Żądania mają nagłówek `X-User-Id: 1`, jak w istniejących testach.
- Najpierw utwórz `CreateClient()`, czyli uruchom seed z domyślną datą `2026-12-01T09:00:00Z`. Potem wywołaj `app.Clock.AdjustTime(DateTimeOffset.Parse("2026-11-25T12:00:00Z"))` (środa).
- Odpowiedź HTTP sprawdzaj jako JSON (`JsonElement[]`), bez nowego typu odpowiedzi w C#.
- Wstaw rezerwacje bezpośrednio do SQLite przez `Db` z kontenera (`app.Services.GetRequiredService<Db>().Open()`) i Dapper z parametrami `DateTime` UTC. Granice wypadają o 06:00 czasu lokalnego, poza godzinami 08:00–20:00 (złota reguła 3), więc API ich nie utworzy. Wymagane kolumny bez wartości domyślnej to `room_id`, `organizer_id`, `cost_center_id`, `title`, `attendees_count`, `starts_at_utc`, `ends_at_utc`, `status`, `cost_minor` i `created_at_utc`.
- Granice tygodnia: Warszawa (np. sala 3 Warta) `2026-11-23T05:00:00Z` jest wliczona, a `2026-11-30T05:00:00Z` nie. Lizbona (np. sala 8 Douro) `2026-11-23T06:00:00Z` jest wliczona, a `2026-11-30T06:00:00Z` nie.
- Rozróżnienie stref: rezerwacja `2026-11-23T05:30:00Z` w sali warszawskiej jest wliczona. Ta sama chwila w sali lizbońskiej nie jest wliczona, bo w Lizbonie jest 05:30, przed początkiem tygodnia.
- Rezerwacja, która zaczęła się przed tygodniem i tylko na niego nachodzi, nie jest wliczona.
- Rezerwacja `cancelled` w tygodniu nie jest wliczona.
- Sala bez pasujących rezerwacji ma `weekly_booking_count = 0`. Nieaktywna sala 6 (Bzura) nadal nie pojawia się na liście.
- Filtry: `?officeId=2` zwraca tylko sale 7, 8 i 9 z licznikami. `?equipment=TABLICA` zwraca sale 1, 2, 3 i 8, bez rozróżniania wielkości liter. Dane wyposażenia pochodzą z seeda.
- Test sprawdza dokładne identyfikatory sal i ich liczniki.
- Tylko `GET /rooms` zwraca nowe pole. `GET /rooms/{id}/availability` się nie zmienia.
- `./check.sh api` przechodzi. Test e2e `api-rooms.spec.ts` po aktualizacji listy kluczy przechodzi, jeśli środowisko e2e jest dostępne.

## Lista zmian w plikach

Ścieżki są względne do `repos/`.

- `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`: dodaj `TimeProvider`, `JOIN offices`, `time_zone` w `RoomRow`, granice dla każdego biura i zliczanie.
- `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`: dodaj `int weekly_booking_count` do `Room`.
- `rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`: nowy plik testów.
- `rezerwo-e2e/tests/api-rooms.spec.ts`: dodaj klucz `weekly_booking_count`. Ta pozycja była pominięta w oryginalnym planie.

## Ryzyka i uwagi

- `rezerwo-reports/raport_tygodniowy.py` (`_week_bounds`) liczy tydzień od poniedziałku 00:00 czasu lokalnego, a nie od 06:00. Raport i API mogą więc dawać różne liczby dla tego samego tygodnia. Raporty są poza zakresem. Warto zgłosić to osobno.
- `Bounds` nie uwzględnia strefy. Jeśli ktoś przekaże do niego dzień UTC zamiast `LocalDay`, wynik w niedzielę wieczorem lub w poniedziałek rano będzie błędny. Dlatego kroki 3–4 zawsze zaczynają od `LocalDay` w strefie biura.
- `BookingService` używa w regule minimalnego wyprzedzenia stałej strefy `Europe/Warsaw` (`defaultZone`). To poza zakresem zadania. Nie zmieniaj tego w REZ-101.
