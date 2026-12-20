# GK2 Smart Stock

**v0.1.5 alpha — dostawy węgla do szopy na węgiel, na tym samym mechanizmie co opał i kłody.**

Niezależna modyfikacja BepInEx 5 do Graveyard Keeper 2 (Steam/Windows).
**v0.1.4 — wersja z potwierdzonym działaniem dostaw kłód z magazynu fabryki.** Dostawy opału i zbieranie kłód z ziemi potwierdzono wcześniej w logu użytkownika z 0.1.3. Użytkownik potwierdził poprawne działanie nowego źródła w grze.
Nie jest wymagany żaden inny mod.

## Działanie

### Nowość 0.1.4: stały zapas kłód na powierzchni

Tartak → natywny tragarz → magazyn fabryki `wood_container_conveyor` → istniejący dostęp na powierzchni `wood_container_conveyor_TOP` → lokalny dostawca → zwykły skład `wood_container` na podwórzu.

- Po wykonaniu zleceń produkcyjnych, dostaw opału i zebraniu luźnych kłód zombie pobiera kłody z fabryki przez górne wejście. Wybiera najmniej zapełniony zwykły skład i przenosi jedną rzeczywistą kłodę na kurs, aż dostępna pojemność składów zostanie wykorzystana lub źródło się wyczerpie.
- Dostawca nie schodzi do fabryki: getter WgoData.Inventory natywnie przekierowuje górny obiekt do magazynu o ID z WGODef.refToOtherWgoInventory. Mod weryfikuje to połączenie i tożsamość Inventory.Data obu obiektów przed pobraniem; dostęp w strefie yard jest jedynym wyjątkiem od zakazu pobierania z chronionych składów.
- Rezerwujemy zwykłe zlecenia dostaw kłód z obu stref. Nie wprowadzamy arbitralnego minimalnego zapasu fabryki. Nie wyciągamy drewna ze zwykłych składów ani z tartaku, nie przenosimy kłód w kółko.
- Natywne dostawy tragarza z tartaku pozostają bez zmian. Pobranie kłody zwalnia miejsce we wspólnym magazynie, więc tragarz może uzupełnić je zgodnie ze swoją dotychczasową logiką.
- Opcja `KlodyZFabryki = true` pozwala wyłączyć tylko nowe źródło. Diagnostyka podaje stan i rezerwacje fabryki oraz konkretne źródło pobrania. Jeśli magazyny nie są naprawdę połączone, mod nie wykonuje dostawy z fabryki.
- Nie obiecujemy stałego pełnego stanu, jeśli produkcja zużywa kłody szybciej niż dostawcy mogą je donosić lub tartak nie zapewnia wystarczającej ilości.


### Nowość 0.1.3: lokalne dostawy kłód (`wood`)

- Kolejność zleceń: natywna produkcja i odbiór produktów → opał (dotychczasowe działanie 0.1.2) → kłody do zwykłego składu `wood_container`.
- Jedna rzeczywista kłoda na kurs. Wybieramy najmniej zapełniony zwykły skład w tej samej strefie, pojemność odczytujemy z natywnego ekwipunku.
- Źródło: pojedyncze kłody `wood` leżące na ziemi w tej samej strefie (natywne DropData), następnie dostępny magazyn źródłowy z MultiInventory. Nie zabieramy kłód ze zwykłych składów ani tartaku. Od 0.1.4 dopuszczamy wyłącznie sprawdzony dostęp TOP do magazynu fabryki.
- Dostawca korzysta z natywnego systemu ruchu. Przy pobieraniu z ziemi do wyznaczania ścieżki wyłączono awaryjną teleportację, a po dotarciu sprawdzamy odległość i czas pobierania. Usuwamy istniejący DropData i przenosimy jego rzeczywisty Item; rozładunek odbywa się natywną metodą Inventory.AddItemToInventory. Nie tworzymy dodatkowej kłody.
- Ponowna kontrola pojemności przed pobraniem i rozładunkiem; jeśli cel wypełni się podczas kursu, stosujemy natywne zachowanie zwrotu niesionego przedmiotu. Wspólny limit jednego dodatkowego zadania na strefę (opał albo kłody).
- Nowa opcja `[SmartStock] Klody = true`. `false` zatrzymuje nowe lokalne zlecenia kłód, pozostawiając opał i wcześniejsze ograniczenia Porter.
- Magazyny `sawmill_wood_container` i `wood_container_conveyor` nie są celami lokalnych dostaw. Zlecenia między strefami pozostają bez zmian.


### Poprawka 0.1.2: drewno opałowe i jednostki ognia

- Skrzynie przechowują zwykłe drewno opałowe (`firewood`), szopy przechowują jednostki ognia (`fire`). To dwa różne ID.
- Dla sprawdzanej wersji gry 1.013.6 używamy przelicznika podanego przez gracza: **2 firewood = 20 fire**, czyli 1 sztuka drewna = 10 jednostek ognia. Przelicznik jest stały dla wersji 0.1.2 i nie został jeszcze odczytany z runtime'owej receptury balansu gry.
- Zombie pobiera rzeczywiste `firewood` przez natywne zlecenie dostawy. Dopiero przy szopie jedna niesiona sztuka jest zużywana i do szopy trafia 10 fire. Jeśli w skrzyni znajduje się gotowe `fire`, obsługiwany jest również transfer 1:1.
- Od 0.1.6 dostawca rozpoczyna uzupełnianie poniżej ustawionego progu (domyślnie 50%) i kończy po osiągnięciu celu. Po zwykłych zadaniach produkcyjnych dostawca może uzupełniać szopę, jeśli jest miejsce na pełną jednostkę przeliczeniową (10 fire). Drobnego braku poniżej 10 fire nie wypełni jednym kawałkiem drewna; nie tracimy paliwa. 
- Przykład: przy 90/500 potrzeba 41 sztuk firewood, przy 0/500 — 50 sztuk. Ilość pojedynczej dostawy jest ograniczona rzeczywistym zapasem źródła, pojemnością szopy oraz wielkością stosu przedmiotu.
- Opał pobierany jest tylko z natywnej listy dostępnych magazynów w strefie; diagnostyka wymienia też pozostałe skrzynie w strefie oraz informację, czy są w MultiInventory. Nie omijamy ograniczeń dostępności gry.

### Lokalni dostawcy

- Natywne zadania produkcyjne i odbiór produktów mają pierwszeństwo. Dopiero gdy dostawca jest wolny, mod może zlecić uzupełnianie opału (fire) w szopie w jego strefie.
- Źródłem jest istniejąca skrzynia/magazyn z listy MultiInventoryWgoDatas dostępnej dla dostawcy. Nie przenosimy opału pomiędzy szopami.
- Rozpoznajemy identyfikatory firewood_shed*, wybieramy najmniej zapełnioną procentowo szopę, odczytujemy natywną wolną pojemność. Nie używamy limitu 500.
- Najwyżej jedno dodatkowe zlecenie na strefę; pojedyncza dostawa najwyżej wielkości stosu opału. Zwykłe zamówienia na dany typ paliwa są rezerwowane konserwatywnie.
- Zadanie używa istniejącego DeliveryOrder, naturalnej drogi i czasu pobierania. Przy rozładunku używana jest natywna metoda Inventory.AddItemToInventory. Dla firewood pobieramy jedną rzeczywistą sztukę z niesionego ładunku i dodajemy równoważne 10 fire; dla fire zachowujemy transfer 1:1. Przy niepełnym dodaniu podejmujemy próbę wycofania wstawionej części i zwrotu zużytej sztuki. Nierozstrzygnięty błąd zatrzymuje konwersję bez zwrotu, aby nie powielać paliwa. Reszta ładunku wraca zgodnie z mechaniką gry.
- Jeśli źródło lub cel zmienią się w trakcie, zlecenie jest anulowane albo rozładowane częściowo. Następne zadanie ponownie podlega priorytetowi produkcji.
- Kłody (wood) zachowują poprzednią obsługę tras Porter.


### Transport między strefami (Porter)

- Uzupełnianie kłód (wood) na istniejących trasach tartaku do rzeczywistej wolnej pojemności magazynów docelowych.
- Od wolnej pojemności odejmowany jest ładunek drewna niesiony do tych samych magazynów.
- Nie ma sztywnego limitu 500. Rozbudowa składu zmienia dostępne miejsce automatycznie.
- Opał (fire) jest oddzielnym przedmiotem. Ograniczenie działa na istniejących trasach dostaw do szop opałowych. Mod nie dodaje tras ani nie tworzy surowców.
- Nie zmienia zamówień miasta, transportu paczek z fabryki, pojemności tragarzy, receptur ani nagród.
- Nie edytuje bezpośrednio plików zapisu i nie wykonuje połączeń sieciowych. Zlecenia Caretaker są natywnymi obiektami gry i mogą zostać zapisane razem z grą.

## Instalacja i aktualizacja (Windows)

1. Zamknij grę i zrób kopię zapisu.
2. W Steam kliknij prawym przyciskiem myszy na Graveyard Keeper 2 → Zarządzaj → Przeglądaj pliki lokalne.
3. W otwartym katalogu gry (obok `GraveyardKeeper2.exe`) utwórz folder `mody`.
4. Pobierz [ZIP z kodem](https://github.com/sliferek2-cmyk/gk2_smartstock/archive/refs/heads/main.zip) i wypakuj go w całości do folderu `mody`. Możesz pozostawić oryginalną nazwę folderu z ZIP-a.
5. Uruchom `Zbuduj-i-zainstaluj.cmd` z wypakowanego folderu. Instalator sam znajdzie katalog gry, przechodząc w górę od własnego położenia. Nie trzeba wybierać folderu ani wpisywać ścieżki. Potrzebujesz lokalnego kompilatora .NET Framework oraz bibliotek BepInEx 5 i Harmony z instalacji gry.
6. Skrypt tworzy `GK2.SmartStock.dll` i instaluje go w `BepInEx/plugins/GK2.SmartStock/`.
7. Po uruchomieniu sprawdź `BepInEx/LogOutput.log`. Szukaj komunikatu `Smart Stock 0.1.4: aktywny; zgodny SHA256; 3 poprawki Porter; Caretaker=aktywny (9 metod); Klody=aktywny`.

Przykładowy układ folderów:

```text
Graveyard Keeper 2/
├── GraveyardKeeper2.exe
├── GraveyardKeeper2_Data/
├── BepInEx/
└── mody/
    └── gk2_smartstock-main/
        ├── Zbuduj-i-zainstaluj.cmd
        ├── Plugin.cs
        ├── SmartStock.cs
        ├── LocalStock.cs
        └── LocalLogs.cs
```

### Kolejne aktualizacje

Rozpakuj nowy ZIP do folderu `mody` (możesz zastąpić poprzedni folder źródłowy lub rozpakować do nowego podfolderu) i ponownie uruchom `Zbuduj-i-zainstaluj.cmd`. Nazwa podfolderu i liczba poziomów zagnieżdżenia nie mają znaczenia. Skrypt aktualizuje tylko DLL tego moda. Nie usuwa konfiguracji ani zapisów gry.

Nie przeszukujemy dysków, rejestru ani bibliotek Steam. Instalator nie używa PowerShella, okna wyboru folderu ani zapamiętanej ścieżki z poprzedniej wersji. Jeśli rozpakujesz mod poza grą, możesz przenieść go do `mody` lub podać ścieżkę ręcznie. Nadal działa przeciągnięcie folderu gry na plik CMD lub przekazanie ścieżki jako argumentu. Parametr `/wybierz` uruchamia wyłącznie tekstowy wybór ścieżki.

Logika kompilacji i kopiowania DLL pozostała niezmieniona; wykrywanie katalogu nadrzędnego wymaga potwierdzenia na Windows.

## Konfiguracja

Plik `BepInEx/config/pl.smartstock.gk2.cfg` powstaje po pierwszym uruchomieniu.

```ini
[SmartStock]
Wlaczony = true
Klody = true
KlodyZFabryki = true

[Ogolne]
Diagnostyka = false
```

Ustaw `Wlaczony = false`, aby zatrzymać nowe zlecenia Smart Stock i przywrócić natywny transport drewna. Rozpoczęta dostawa Caretaker może zostać dokończona.
Diagnostyka zapisuje wolną pojemność, drewno w drodze, decyzje Porter oraz wpisy Smart Stock Caretaker: zlecenie, zrodlo, dostarczono_fire, brak_dostepnego_opalu i szopy_pelne. Wpisy zawierają strefę, identyfikator magazynu i osobne liczniki firewood/fire. Powtarzające się stany są ograniczane; skan nowych zleceń najwyżej raz na 3 sekundy na strefę.
Przed odinstalowaniem lub powrotem do 0.1.0 ustaw Wlaczony = false, uruchom grę, pozwól zakończyć bieżące dostawy, zapisz grę i zamknij ją. Natywne oznaczone zlecenia mogą być obecne w zapisie podczas transportu. Zachowaj kopię zapisu sprzed instalacji. Następnie usuń tylko katalog `BepInEx/plugins/GK2.SmartStock/`.

## Współpraca ze Smart Porters

[Smart Porters v0.1.0](https://github.com/sliferek2-cmyk/gk2_zam-wienia) pozostaje oddzielnym modem do obsługi zamówień.
Oba projekty mają niezależne identyfikatory BepInEx i Harmony, pliki DLL, konfiguracje i instalatory. Używają tych samych metod gry, ale zakresy działania są rozłączne: Smart Stock pomija stację fabryczną obsługującą zamówienia. Można je instalować niezależnie. Użytkownik potwierdził działanie Smart Stock v0.1.2; nie przeprowadzono pełnych testów regresji współpracy obu modów.

**Jeśli zainstalowałeś wcześniejszy połączony prototyp Smart Porters v0.2:** najpierw zastąp go wersją Smart Porters v0.1 z głównej gałęzi starego repozytorium (lub usuń połączony mod, jeśli chcesz używać wyłącznie Smart Stock). Nie instaluj dwóch wersji tej samej logiki jednocześnie.

## Testy i ograniczenia

### Testy regresji wersji 0.1.4 (na kopii zapisu)

1. Ustaw `Klody = true`, `KlodyZFabryki = true`, `Diagnostyka = true`. Pozostaw aktywnego lokalnego dostawcę, wolne miejsca w zwykłych składach na podwórzu i kłody w magazynie fabryki połączonym z dostępem na powierzchni.
2. Usuń luźne kłody z ziemi, aby od razu przetestować nowe źródło. Po zakończeniu produkcji i dostaw opału oczekuj wpisu `Smart Stock Klody: strefa=yard fabryka=stan=...`, a następnie `zrodlo=wood_container_conveyor_TOP` i `dostarczono_klode=1`.
3. Sprawdź, czy po każdym kursie magazyn fabryki traci jedną kłodę, a zwykły skład zyskuje jedną (pomijając dostawy i zużycie w międzyczasie). Sprawdź, czy tartak uzupełnia zwolnione miejsce, a pełne składy zatrzymują kolejne zadania.
4. Sprawdź regresję: zbieranie z ziemi, dostawy opału 1:10, zwykła produkcja, wyłączenie tylko źródła fabrycznego.

Nowe źródło korzysta z istniejących metod zweryfikowanych w Assembly-CSharp 1.013.6 (WgoData.Inventory, WorldData.GetWgoData, Inventory.RemoveItemById i natywny pickup). Użytkownik potwierdził poprawne działanie dostaw z magazynu fabryki w wersji 0.1.4. Pełne testy regresji, w tym bilans transportu i zapis/wczytanie, nie zostały niezależnie zweryfikowane. Nowy instalator wykrywający katalog nadrzędny pozostaje do odrębnego potwierdzenia na Windows.


### Test wersji 0.1.3 (na kopii zapisu)

1. Ustaw Diagnostyka = true. Pozostaw aktywnego lokalnego dostawcę, pusty zwykły skład i 2–3 kłody na ziemi w jego strefie.
2. Poczekaj na zakończenie zwykłych zleceń i dostaw opału. Sprawdź, czy zombie podchodzi do rzeczywistej kłody, niesie ją do składu i rozładowuje.
3. Sprawdź bilans: liczba kłód na ziemi + w składach + w niesionym ładunku nie powinna wzrosnąć ani zmaleć (pomijając produkcję/zużycie).
4. Przetestuj pełny skład, usunięcie kłody przez gracza przed pobraniem, wypełnienie składu w trakcie drogi, brak dostępnej ścieżki, kilku dostawców, zapis i ponowne wczytanie.
5. Sprawdź regresję: dostawy firewood → fire 1:10, zwykłe zlecenia produkcyjne i transport między strefami.

Szukaj wpisów `Smart Stock Klody: ... zlecenie`, `zrodlo=ziemia`, `pobrano_klode_z_ziemi`, `dostarczono_klode=1`, `brak_dostepnych_klod`, `sklady_pelne` lub `brak_sciezki_do_klody`.

Nowe metody i identyfikator zwykłego składu sprawdzono statycznie w Assembly-CSharp 1.013.6 i wcześniejszym zapisie. Log użytkownika z wersji 0.1.3 potwierdza siedem dostarczonych kłód z ziemi i poprawne dostawy opału bez błędów; pełne testy regresji, w tym zapis/wczytanie, nie zostały niezależnie wykonane. W razie problemu wyłącz Klody, pozwól zakończyć rozpoczęte kursy i korzystaj z kopii zapisu. 


### Testy regresji (0.1.2)

- Skrzynia z 50 firewood i szopa 0/500: po dostawach skrzynia 0 firewood, szopa 500 fire (pomijając zużycie w międzyczasie). Przy 90/500 i co najmniej 41 firewood dostawy uzupełniają 410 fire. Przy 495/500 nie zużywamy całej sztuki na brakujące 5 fire.
- Aktywne zlecenie produkcyjne: zachowanie bez zmian; dostawy opału nie powinny przejąć tego zadania.
- Brak opału w skrzyniach, pełna szopa, dwie szopy i dwóch dostawców: brak nowych niepotrzebnych kursów i brak przerzucania opału między szopami.
- Zmiana zawartości skrzyni lub szopy podczas transportu, przeniesienie celu, zapis/wczytanie, wyłączenie i powrót do 0.1.0: sprawdzić zachowanie oraz bilans opału.
- Sprawdzić sumę opału w skrzyniach, szopach i niesionych ładunkach przed/po dostawie. Samo załadowanie Harmony nie potwierdza działania transportu.

**Status:** Metody i przebieg IL sprawdzone statycznie względem dostarczonego Assembly-CSharp.dll (1.013.6), w tym mutacja Item.Count przy rozładunku, natywne pobranie z Inventory.RemoveItemById i setter Item.Count. Przelicznik 10 pochodzi z obserwacji gracza; nie jest potwierdzony przez zasoby balansu. Użytkownik potwierdził poprawne działanie wersji 0.1.2 w swojej grze 12.12.2026. Pełnej macierzy testów regresji nie zweryfikowano niezależnie. Instalacja wymaga lokalnego kompilatora Windows i bibliotek z instalacji gry. Przed aktualizacją zalecana jest kopia zapisu.


- Pełny skład: brak nowych pobrań drewna.
- Wolne 50 jednostek, 20 w drodze: najwyżej 30 nowych jednostek.
- Po zużyciu drewna: ponowne dostawy.
- Rozbudowa składu: większa dostępna pojemność.
- Dwa niezależne składy i dwa tragarze: rezerwacje ładunków według magazynu docelowego.
- Pozostałe surowce i zamówienia: bez zmian.
- Instalacja obu modów, wyłączenie i odinstalowanie każdego z osobna.

Kod wykorzystuje natywne metody pojemności i rozwiązywania tras z dotychczasowego prototypu. Weryfikuje dokładny SHA-256 Assembly-CSharp.dll z wersji 1.013.6. Niezgodny plik wyłącza poprawki. Dla częściowo wspólnych tras rezerwacja ładunku jest konserwatywna. Mod nie cofa drewna pobranego przed zmianą pojemności.
Rozdzielenie źródeł i zakresów sprawdzono statycznie. Działanie dostaw opału, zbierania kłód z ziemi i dostaw z magazynu fabryki potwierdził użytkownik; pozostałe scenariusze wymagają odrębnych testów.

Repozytorium zawiera wyłącznie kod własny i skrypt kompilacji, bez oryginalnych bibliotek gry, zapisów lub gotowego DLL.


## 0.1.5: szopa na węgiel

- Nowe lokalne dostawy `coal` wykorzystują dotychczasowe DeliveryOrder, naturalną drogę, natywny odbiór i wspólną funkcję rozładunku opału. Nie dodano żadnych hooków Harmony. Szopa na węgiel otrzymuje `fire` po zużyciu rzeczywistej sztuki węgla: 1 coal = 20 fire. Mod wykrywa ID strefowego celu z receptury GameBalance (1 coal -> 20 fire w addItemsToWgoOnFinish, isFuelCraft, bez losowego uzysku) i weryfikuje isFuelContainer. Jeśli receptura nie pasuje, nie zleca dostaw węgla. Dane receptury ze strony https://wikily.gg/graveyard-keeper-2/crafting-stations/coal-shed; dodatkowa weryfikacja w runtime.
- Źródła: lokalne natywne magazyny z węglem; jeśli brak dostępnego źródła, sprawdzony fizyczny dostęp `_TOP` na podwórzu do składu fabryki, o ile istnieje, ma poprawny refToOtherWgoInventory, ten sam korzeń Item i uprawniony magazyn w `conveyor` lub `conveyor_storage`. Rezerwacje zwykłych zleceń w obu strefach są respektowane. Nie potwierdzono, że taki dostęp do węgla istnieje na każdej mapie. Nie tworzymy nowej trasy tragarza z kopalni i nie teleportujemy surowców.
- Wybieramy najmniej zapełnioną szopę, która może przyjąć cały przelicznik. Maksymalna dostawa: min(wolne miejsce / 20, dostępny węgiel, rozmiar stosu). Nie używamy limitu 500. Najpierw zwykłe zlecenia produkcyjne, potem opał lub węgiel, następnie kłody. Jedno dodatkowe zlecenie na strefę, skan jak dotychczas co 3 s. Zabezpieczenia przed podwójnym liczeniem i częściową konwersją pozostają wspólne z opałem. Zwykła szopa nie dostaje węgla, szopa węglowa nie dostaje drewna opałowego.
- `[SmartStock] Wegiel = true` (domyślnie); false wyłącza nowe dostawy węgla. Pozostałe opcje bez zmian. Aktualizacja z 0.1.4 archiwizuje stary DLL w aktualnym Mod Managerze i zachowuje konfigurację. Kompilacja C# i test rzeczywistej dostawy na Windows pozostają do wykonania.

### Test w grze (do wykonania)

1. Zbuduj szopę na węgiel, zapewnij lokalnego dostawcę i węgiel w dostępnej skrzyni w tej strefie. Log powinien wskazać wykryte ID szopy i recepturę.
2. Sprawdź kurs: gdy jest 100 wolnych jednostek paliwa, maksymalnie 5 coal zostaje zużyte i 100 fire trafia do szopy. Przy 19 wolnych jednostkach bez dostawy. Wcześniejszy stan szopy może wpływać na dokładny kurs przez inne zlecenia i zużycie.
3. Sprawdź niedostępne i pełne źródła, zmiany pojemności podczas marszu, zwykłą szopę drewna i kłody, priorytet produkcji. Przy braku węgla w lokalnych skrzyniach, sprawdź ewentualny rzeczywisty dostęp do składu fabryki. Wyłącz Wegiel; nie powstają nowe zlecenia węgla.

## Smart Stock 0.1.6 alpha — progi dostaw lokalnych

Lokalni dostawcy (Caretaker) rozpoczynają dodatkowy cykl uzupełniania konkretnej szopy lub składu ściśle poniżej 50% rzeczywistej pojemności. Rozpoczęty cykl trwa do pełna (lub do braku miejsca na całą jednostkę konwersji węgla), także po przekroczeniu 50%. Po zakończeniu pojedyncze zużycie nie rozpoczyna nowego cyklu. Zapełnienie uwzględnia rzeczywistą wolną pojemność z API gry, nie globalny limit F6. Cykle są osobne dla magazynów i resetują się przy zmianie świata. Nie zmieniono natywnych dostaw tragarzy z tartaku ani zamówień miasta, priorytetów produkcji, rezerwacji i kontroli bezpieczeństwa podczas rzeczywistego pobrania/rozładunku.

```ini
[Optymalizacja]
ProgOpalu = 50
ProgWegla = 50
ProgKlod = 50
CelUzupelniania = 100
```

Wartości procentowe 1–100, cel nie niższy niż próg. Najpierw mierzymy zapotrzebowanie szop; źródła opału/węgla wyszukujemy tylko gdy istnieje potrzebujący cel. Bez możliwej dostawy skan nowych zleceń odczekuje 10 s na strefę (przy aktywnej dostawie dotychczasowe 3 s). To ograniczenie częstotliwości, nie jeszcze indeks zdarzeniowy. Testy niezależnej polityki są w tests/RefillPolicyTests.cs; kompilacja np. csc /out:RefillTests.exe RefillPolicy.cs tests/RefillPolicyTests.cs. Sprawdź w kopii zapisu uzupełnienie 49% -> 100%, brak nowych zleceń po zejściu do 99%, kolejne kłody pojedynczo, osobne składy, węgiel, zmianę pojemności oraz zapisywanie i wczytywanie. Nie potwierdzono kompilacji z bibliotekami gry ani wydajności w Unity.

## Smart Stock 0.1.7 alpha — marmur do fabryki

Włączona domyślnie funkcja `MarmurFabryka` wykorzystuje **natywnych tragarzy** ze stacji, których `PorterStationDef.items` obejmuje duży marmur (ID zawiera `marble`, typ Big, stos 1). W pierwszej kolejności sprawdza istniejące customTargets, następnie fizyczny dostęp w natywnej strefie docelowej. Magazyn musi mieć identyfikator składu marmuru, znajdować się w `conveyor` lub `conveyor_storage` i dopuszczać dany przedmiot w filtrach. Dostęp powierzchniowy `_TOP` musi prowadzić do dokładnie tego samego korzenia ekwipunku co skład fabryki. Jeżeli nie da się potwierdzić celu, pozostaje natywna trasa; log zawiera ID stacji, towaru i strefy. Nie tworzymy fikcyjnego marmuru ani nowej trasy między mapami.

```ini
[SmartStock]
MarmurFabryka = true

[Optymalizacja]
ProgMarmuru = 50
```

Ściśle poniżej progu rozpoczyna się cykl do 100% rzeczywistej pojemności danego składu. Ładunki już w plecakach tragarzy jadących do tego samego składu są rezerwowane; nie pobieramy ze składu docelowego przez alias. Po udanym dojściu tylko marmur trafia do zweryfikowanego celu, także gdy natywna lista magazynów jest pusta. Natywne metody rozładunku odejmują wyłącznie przyjęte sztuki i odpowiednie znaczniki dużego ładunku. Nieudana droga wychodząca (Fail, nie Canceled) jest ponawiana co najmniej po 5 s, bez teleportacji. Pełny cel nie przyjmuje dodatkowych sztuk; już niesiony ładunek pozostaje w plecaku. W razie braku fizycznie dostępnej trasy mod nie omija przeszkód.

Progi są transientne i resetują się przy zmianie świata. Nie zmieniono produkcji kamieniarzy, ustawień zaznaczonych towarów na stacji, zwykłych tras innych towarów, ani F6/F9. Uzupełnianie dotyczy stacji z potwierdzonym celem fabrycznym; jeśli stacja normalnie zawozi marmur do innego składu w tej samej strefie, w trakcie tej funkcji pierwszeństwo ma fabryka, a po zamknięciu cyklu nie podejmuje nowych ładunków marmuru na tej trasie.

**Testy przed użyciem w głównym zapisie:** uruchom na kopii zapisu, włącz Diagnostyka, sprawdź 49% → 100%, dokładne 50% bez startu, 99% po pełnym cyklu, dwa tragarze, stan pełny/zmianę pojemności w trakcie drogi, istniejący ładunek, nieudaną drogę, sprawny transport kamienia i drewna oraz wyłączenie opcji. W logu szukaj `Smart Stock MarmurFabryka`, `rozladunek`, `ponowienie drogi` i rzeczywistych ID. Testy `tests/FactoryMarbleTests.cs` wykonują kontroler na atrapach natywnego API, nie na działającej grze. Kompilacja z rzeczywistymi bibliotekami i test integracyjny w Unity wymagane przed uznaniem wersji za stabilną.
