# REZ-101: Lista zmian w plikach

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController`. Pobierz strefę czasową biura przez projekcję `RoomRow`. Wyznacz lokalny dzień przez `FinanceWeek.LocalDay(now, zone)` (zwraca `DateOnly`). Pobierz lokalne granice przez `FinanceWeek.Bounds(day, zone)`, a gdy lokalny `now` jest przed poniedziałkową 06:00, cofnij się o tydzień. Przelicz obie granice na UTC przez `TimeZoneInfo.ConvertTimeToUtc` i dopiero wtedy porównaj je z `starts_at_utc`. Regułę tygodnia opisuje `.plans/REZ-101.md`, a jej źródłem jest OpenWiki `openwiki/week-policy.md#finance-week`. Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy.

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Użyj stałego zegara dla Warszawy i Lizbony. Sprawdź obie granice tygodnia, anulowane rezerwacje, liczniki zerowe i oba filtry sal.
