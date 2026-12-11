# GK2 Smart Stock

Niezależna modyfikacja BepInEx 5 do Graveyard Keeper 2 (Steam/Windows).
**v0.1.0 — wersja testowa.** Wyodrębniona z prototypu Smart Porters v0.2.
Nie jest wymagany żaden inny mod.

## Działanie

- Uzupełnianie kłód (wood) na istniejących trasach tartaku do rzeczywistej wolnej pojemności magazynów docelowych.
- Od wolnej pojemności odejmowany jest ładunek drewna niesiony do tych samych magazynów.
- Nie ma sztywnego limitu 500. Rozbudowa składu zmienia dostępne miejsce automatycznie.
- Opał (fire) jest oddzielnym przedmiotem. Ograniczenie działa na istniejących trasach dostaw do szop opałowych. Mod nie dodaje tras ani nie tworzy surowców.
- Nie zmienia zamówień miasta, transportu paczek z fabryki, pojemności tragarzy, receptur ani nagród.
- Nie modyfikuje plików zapisu i nie wykonuje połączeń sieciowych.

## Instalacja (Windows)

1. Zamknij grę i zrób kopię zapisu.
2. Pobierz [ZIP z kodem](https://github.com/sliferek2-cmyk/gk2_smartstock/archive/refs/heads/main.zip) i rozpakuj cały folder.
3. Uruchom `Zbuduj-i-zainstaluj.cmd` i podaj katalog gry. Potrzebujesz lokalnego kompilatora .NET Framework oraz bibliotek BepInEx 5 i Harmony z instalacji gry.
4. Skrypt tworzy `GK2.SmartStock.dll` i instaluje go w `BepInEx/plugins/GK2.SmartStock/`.
5. Po uruchomieniu sprawdź `BepInEx/LogOutput.log`. Szukaj komunikatu `Smart Stock 0.1.0: aktywny; zgodny SHA256; 3 poprawki Harmony.`

## Konfiguracja

Plik `BepInEx/config/pl.smartstock.gk2.cfg` powstaje po pierwszym uruchomieniu.

```ini
[SmartStock]
Wlaczony = true

[Ogolne]
Diagnostyka = false
```

Ustaw `Wlaczony = false` i uruchom ponownie grę, aby przywrócić natywny transport drewna.
Diagnostyka zapisuje wolną pojemność, drewno w drodze i decyzję o pobraniu.
Aby odinstalować, zamknij grę i usuń tylko katalog `BepInEx/plugins/GK2.SmartStock/`.

## Współpraca ze Smart Porters

[Smart Porters v0.1.0](https://github.com/sliferek2-cmyk/gk2_zam-wienia) pozostaje oddzielnym modem do obsługi zamówień.
Oba projekty mają niezależne identyfikatory BepInEx i Harmony, pliki DLL, konfiguracje i instalatory. Używają tych samych metod gry, ale zakresy działania są rozłączne: Smart Stock pomija stację fabryczną obsługującą zamówienia. Można je instalować niezależnie; współpraca obu wymaga jeszcze testu w grze.

**Jeśli zainstalowałeś wcześniejszy połączony prototyp Smart Porters v0.2:** najpierw zastąp go wersją Smart Porters v0.1 z głównej gałęzi starego repozytorium (lub usuń połączony mod, jeśli chcesz używać wyłącznie Smart Stock). Nie instaluj dwóch wersji tej samej logiki jednocześnie.

## Testy i ograniczenia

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
