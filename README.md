# GK2 Smart Stock

Niezależna modyfikacja BepInEx 5 do Graveyard Keeper 2 (Steam/Windows).
**v0.1.1 — wersja eksperymentalna (Caretaker).** Nie została jeszcze skompilowana ani przetestowana w uruchomionej grze.
Nie jest wymagany żaden inny mod.

## Działanie

### Lokalni dostawcy (nowość w 0.1.1)

- Natywne zadania produkcyjne i odbiór produktów mają pierwszeństwo. Dopiero gdy dostawca jest wolny, mod może zlecić uzupełnianie opału (fire) w szopie w jego strefie.
- Źródłem jest istniejąca skrzynia/magazyn z listy MultiInventoryWgoDatas dostępnej dla dostawcy. Nie przenosimy opału pomiędzy szopami.
- Rozpoznajemy identyfikatory firewood_shed*, wybieramy najmniej zapełnioną procentowo szopę, odczytujemy natywną wolną pojemność. Nie używamy limitu 500.
- W wersji testowej najwyżej jedno dodatkowe zlecenie na strefę; pojedyncza dostawa najwyżej wielkości stosu opału. Zwykłe zamówienia paliwa są rezerwowane konserwatywnie.
- Zadanie używa istniejącego DeliveryOrder, naturalnej drogi i czasu pobierania. Przy rozładunku natywna metoda Inventory.AddItemToInventory zużywa rzeczywisty niesiony przedmiot; reszta wraca zgodnie z mechaniką gry. Bez teleportacji i tworzenia opału.
- Jeśli źródło lub cel zmienią się w trakcie, zlecenie jest anulowane albo rozładowane częściowo. Następne zadanie ponownie podlega priorytetowi produkcji.
- Kłody (wood) zachowują poprzednią obsługę tras Porter.


- Uzupełnianie kłód (wood) na istniejących trasach tartaku do rzeczywistej wolnej pojemności magazynów docelowych.
- Od wolnej pojemności odejmowany jest ładunek drewna niesiony do tych samych magazynów.
- Nie ma sztywnego limitu 500. Rozbudowa składu zmienia dostępne miejsce automatycznie.
- Opał (fire) jest oddzielnym przedmiotem. Ograniczenie działa na istniejących trasach dostaw do szop opałowych. Mod nie dodaje tras ani nie tworzy surowców.
- Nie zmienia zamówień miasta, transportu paczek z fabryki, pojemności tragarzy, receptur ani nagród.
- Nie edytuje bezpośrednio plików zapisu i nie wykonuje połączeń sieciowych. Zlecenia Caretaker są natywnymi obiektami gry i mogą zostać zapisane razem z grą.

## Instalacja (Windows)

1. Zamknij grę i zrób kopię zapisu.
2. Pobierz [ZIP z kodem](https://github.com/sliferek2-cmyk/gk2_smartstock/archive/refs/heads/fix/smart-stock-v0.1.1.zip) i rozpakuj cały folder.
3. Uruchom `Zbuduj-i-zainstaluj.cmd` i podaj katalog gry. Potrzebujesz lokalnego kompilatora .NET Framework oraz bibliotek BepInEx 5 i Harmony z instalacji gry.
4. Skrypt tworzy `GK2.SmartStock.dll` i instaluje go w `BepInEx/plugins/GK2.SmartStock/`.
5. Po uruchomieniu sprawdź `BepInEx/LogOutput.log`. Szukaj komunikatu `Smart Stock 0.1.1: aktywny; zgodny SHA256; 3 poprawki Porter; Caretaker=aktywny (8 metod)`

## Konfiguracja

Plik `BepInEx/config/pl.smartstock.gk2.cfg` powstaje po pierwszym uruchomieniu.

```ini
[SmartStock]
Wlaczony = true

[Ogolne]
Diagnostyka = false
```

Ustaw `Wlaczony = false`, aby zatrzymać nowe zlecenia Smart Stock i przywrócić natywny transport drewna. Rozpoczęta dostawa Caretaker może zostać dokończona.
Diagnostyka zapisuje wolną pojemność, drewno w drodze, decyzje Porter oraz wpisy Smart Stock Caretaker: zlecenie, zrodlo, dostarczono, brak_dostepnego_opalu_poza_szopami i szopy_pelne, wraz z liczbą wykrytych magazynów i surowym stanem opału, gdy żadne źródło nie jest dostępne. Powtarzające się stany są ograniczane; skan nowych zleceń najwyżej raz na 3 sekundy na strefę.
Przed odinstalowaniem lub powrotem do 0.1.0 ustaw Wlaczony = false, uruchom grę, pozwól zakończyć bieżące dostawy, zapisz grę i zamknij ją. Natywne oznaczone zlecenia mogą być obecne w zapisie podczas transportu. Zachowaj kopię zapisu sprzed instalacji. Następnie usuń tylko katalog `BepInEx/plugins/GK2.SmartStock/`.

## Współpraca ze Smart Porters

[Smart Porters v0.1.0](https://github.com/sliferek2-cmyk/gk2_zam-wienia) pozostaje oddzielnym modem do obsługi zamówień.
Oba projekty mają niezależne identyfikatory BepInEx i Harmony, pliki DLL, konfiguracje i instalatory. Używają tych samych metod gry, ale zakresy działania są rozłączne: Smart Stock pomija stację fabryczną obsługującą zamówienia. Można je instalować niezależnie; współpraca obu wymaga jeszcze testu w grze.

**Jeśli zainstalowałeś wcześniejszy połączony prototyp Smart Porters v0.2:** najpierw zastąp go wersją Smart Porters v0.1 z głównej gałęzi starego repozytorium (lub usuń połączony mod, jeśli chcesz używać wyłącznie Smart Stock). Nie instaluj dwóch wersji tej samej logiki jednocześnie.

## Testy i ograniczenia

### Scenariusze do wykonania w grze (0.1.1)

- Skrzynia z opałem w strefie i częściowo pusta szopa: dostawca po zakończeniu produkcji ma pobrać opał ze skrzyni, donieść go do szopy i zapełniać ją w kolejnych kursach.
- Aktywne zlecenie produkcyjne: zachowanie bez zmian; dostawy opału nie powinny przejąć tego zadania.
- Brak opału w skrzyniach, pełna szopa, dwie szopy i dwóch dostawców: brak nowych niepotrzebnych kursów i brak przerzucania opału między szopami.
- Zmiana zawartości skrzyni lub szopy podczas transportu, przeniesienie celu, zapis/wczytanie, wyłączenie i powrót do 0.1.0: sprawdzić zachowanie oraz bilans opału.
- Sprawdzić sumę opału w skrzyniach, szopach i niesionych ładunkach przed/po dostawie. Samo załadowanie Harmony nie potwierdza działania transportu.

**Status:** Metody i przebieg IL sprawdzone statycznie względem dostarczonego Assembly-CSharp.dll (1.013.6), w tym mutacja Item.Count przy rozładunku. Nie wykonano kompilacji C# ani testu gry. Potrzebny lokalny kompilator Windows i biblioteki z instalacji użytkownika. Nie używać na jedynym zapisie.


- Pełny skład: brak nowych pobrań drewna.
- Wolne 50 jednostek, 20 w drodze: najwyżej 30 nowych jednostek.
- Po zużyciu drewna: ponowne dostawy.
- Rozbudowa składu: większa dostępna pojemność.
- Dwa niezależne składy i dwa tragarze: rezerwacje ładunków według magazynu docelowego.
- Pozostałe surowce i zamówienia: bez zmian.
- Instalacja obu modów, wyłączenie i odinstalowanie każdego z osobna.

Kod wykorzystuje natywne metody pojemności i rozwiązywania tras z dotychczasowego prototypu. Weryfikuje dokładny SHA-256 Assembly-CSharp.dll z wersji 1.013.6. Niezgodny plik wyłącza poprawki. Dla częściowo wspólnych tras rezerwacja ładunku jest konserwatywna. Mod nie cofa drewna pobranego przed zmianą pojemności.
Rozdzielenie źródeł i zakresów sprawdzono statycznie. Kompilacja, działanie transportu i zgodność z drugim modem nie są jeszcze potwierdzone w uruchomionej grze.

Repozytorium zawiera wyłącznie kod własny i skrypt kompilacji, bez oryginalnych bibliotek gry, zapisów lub gotowego DLL.
