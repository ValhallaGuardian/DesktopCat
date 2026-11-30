# DesktopCat 🐱

Lekka aplikacja WPF (.NET 8) – kotek na pulpicie z wirtualnymi fence'ami,
w których można dowolnie grupować ikony. Domyślny fence ma nazwę "Kocia kuweta".

## Pobieranie i pierwsze uruchomienie
Pobierz ZIP z najnowszego wydania w sekcji [GitHub Releases](https://github.com/ValhallaGuardian/DesktopCat/releases),
rozpakuj go do wybranego folderu i uruchom `DesktopCat.exe` — instalacja ani uprawnienia administratora nie są wymagane.
Windows SmartScreen może wyświetlić ostrzeżenie, ponieważ plik nie jest podpisany; przed uruchomieniem sprawdź,
czy pobierasz go z sekcji Releases tego repozytorium.

## Budowanie
    dotnet build
    dotnet publish -c Release        # jeden plik .exe, self-contained, ~60-75 MB

Wymagane: Windows 10/11, .NET 8 SDK.

## Zachowanie (fence'e wirtualne)
- Pliki NIE są przenoszone ani usuwane: pozostają na pulpicie. Przynależność ikon do fence'ów zapisuje plik
  %LOCALAPPDATA%\DesktopCat\fences.json (zapis atomowy, z opóźnieniem 800 ms).
- Na czas działania kotka prawdziwe ikony pulpitu są ukryte (ukrycie kontrolki listy Eksploratora, nie zmiana ustawień Windows),
  a Ty widzisz je w fence'ach. Zamknięcie kotka z menu przywraca ikony. Gdyby proces zginął awaryjnie:
  restart Eksploratora albo wylogowanie przywraca ikony; ponowne uruchomienie kotka i "Zakończ" też.
- Domyślny fence "Kocia kuweta": każda ikona, która nie leży w żadnym fence'u (także nowa), trafia tam automatycznie.
  Wykrywanie: 2 FileSystemWatchery (pulpit użytkownika i publiczny, bez podfolderów) + debounce 400 ms. Bez odpytywania.
- "Posprzątaj" = ponowne przeszukanie pulpitu (nowe ikony -> kuweta). Kotek reaguje ruchem ogonem na nowe ikony.
- Fence'e: tworzenie, zmiana nazwy, usuwanie (ikony wracają do kuwety), zwijanie (dwuklik / strzałka), rozciąganie za krawędzie,
  przeciąganie ikon między fence'ami (Ctrl+klik = wiele), menu ikony: Otwórz / Przenieś do / Pokaż w Eksploratorze / Usuń do kosza.
- Ikony, których chwilowo nie ma, zostają w swoim fence'u 14 dni (instalator kasujący i odtwarzający skrót nie wyrzuca go z Twojego fence'a).
- Przywołanie kotka: Ctrl+Alt+K (do kursora), menu fence'a "Przywołaj kotka tutaj", menu w zasobniku (środek ekranu).

## Warstwa pulpitu i monitory
- Kotek i fence'e są zawsze POD oknami aplikacji i pod pełnym ekranem (hak WM_WINDOWPOSCHANGING wymusza HWND_BOTTOM),
  ale nad tapetą i ikonami. Kotek ma WS_EX_NOACTIVATE – kliknięcie nie wyciąga go na wierzch.
  Przez cały czas można go użyć z ikony w zasobniku (Posprzątaj / Pokaż-Ukryj).
- Kotka można przeciągnąć na dowolny monitor (pozycja w pikselach wirtualnego pulpitu, manifest PerMonitorV2).
- Po zmianie konfiguracji monitorów (WM_DISPLAYCHANGE): jeśli monitor kotka zniknął, wraca w prawy dolny róg głównego ekranu.

## Spacerki
- Co 20–60 s kotek losuje punkt na dowolnym monitorze i do niego idzie (~70 DIP/s), patrząc w stronę marszu.
- Trasa jest sprawdzana z góry: musi w całości prowadzić po monitorach (bez "pustki" między ekranami o różnym układzie).
  Jeśli się nie da – kotek zostaje i próbuje później.
- Spacer przerywa: złapanie kotka, menu, "Posprzątaj", pauza, ukrycie, zmiana monitorów, ustawienie "Kotek spaceruje" (wył.).
- Gra/film/prezentacja na pełnym ekranie = brak spacerów (okno pierwszoplanowe musi pokrywać cały obszar monitora).
- CPU: w bezruchu jeden timer raz na 20–60 s; timer 30 fps tylko podczas spaceru.

## Diagnostyka
- Błędy startu pokazują się w oknie komunikatu; pełny log: %LOCALAPPDATA%\DesktopCat\log.txt
- Drugie uruchomienie wyświetla komunikat zamiast cicho się zamykać.
- Uruchamiaj z folderu publish (lub użyj single-file z IncludeNativeLibrariesForSelfExtract).

## Win+D
- Zdarzenia systemowe (zmiana okna pierwszoplanowego, minimalizacja) uruchamiają krótkie sprawdzenie (debounce 250 ms).
- Gdy pulpit jest aktywny i na ekranie nie ma żadnego zwykłego okna aplikacji: kotek i fence'e wychodzą na wierzch.
- Gdy pojawia się okno aplikacji: wracają na dół, pod okna i pod pełny ekran.

## Uwagi do budowania
- TargetFramework: net8.0-windows10.0.17763.0.
- Publikacja: bin\\Release\\net8.0-windows10.0.17763.0\\win-x64\\publish\\
- Rozpakowuj ZIP do CZYSTEGO folderu: stare pliki z poprzednich wersji (np. Core\\DesktopOrganizer.cs, Core\\FileClassifier.cs)
  powodują konflikty typów.

## Menu pulpitu, ikony po zamknięciu
- Wpisy "Przywołaj kotka" i "Nowy fence tutaj…" są dopisywane do klasycznego menu prawego przycisku na pulpicie
  (HKCU\\Software\\Classes\\DesktopBackground\\Shell, bez uprawnień administratora; można je wyłączyć w ustawieniach).
  Win11: klasyczne menu = "Pokaż więcej opcji" / Shift+F10. Nowe menu Win11 wymaga paczki MSIX z rozszerzeniem powłoki.
- Wpis uruchamia DesktopCat.exe z parametrem (--summon / --newfence); działający kotek odbiera polecenie przez zdarzenie
  systemowe, a drugi proces się kończy. Miejsce przywołania = punkt kliknięcia prawym na pulpicie.
- Ikony pulpitu wracają: przy zamknięciu z menu, po awarii i po zabiciu procesu (lekki proces pomocniczy
  "DesktopCat.exe --watch <pid>" czeka na koniec głównego i przywraca ikony). W Menedżerze zadań zobaczysz więc 2 procesy.

## Zasobnik, spis fence'ów, menu ikon
- Ikona w zasobniku (przy zegarze; na Windows 11 ewentualnie w ukrytych ikonach "^": przeciągnij ją na pasek albo włącz w
  Ustawienia > Personalizacja > Pasek zadań > Inne ikony na pasku): Pokaż/ukryj kotka, Przywołaj, Posprzątaj, Spis fence'ów,
  Nowy fence, Fence'e włączone, Ustawienia, Informacje (wersja, licencja MIT), Zamknij.
- Spis fence'ów (też z menu kotka i menu pulpitu): lista, tworzenie, zmiana nazwy, pokazanie na ekranie, usuwanie z potwierdzeniem.
  Po usunięciu fence'a ikony trafiają do Kociej kuwety.
- Prawy klik na ikonie w fence'u = systemowe menu powłoki (IContextMenu) + pozycje: Przenieś do fence'a, Zmień nazwę, Pokaż w Eksploratorze.
  Wyłączalne w ustawieniach (wtedy menu zapasowe).
- Okna dialogowe i okna ustawień wymuszają fokus przez DesktopLayer.ForceForeground; polecenia z menu pulpitu przekazują
  procesowi kotka prawo do przejęcia pierwszego planu przez AllowSetForegroundWindow.

## Zasobnik (własna implementacja)
- Ikona w zasobniku to Shell_NotifyIcon z natywnym menu (Core/TrayIcon.cs); pakiet H.NotifyIcon został usunięty.
- Na Windows 11 ikona jest raz przypinana do paska (HKCU\\Control Panel\\NotifyIconSettings\\...\\IsPromoted).
- Log (%LOCALAPPDATA%\\DesktopCat\\log.txt) zapisuje start programu, dodanie ikony do zasobnika i polecenia z menu pulpitu.
- Okna dialogowe używają kolorów systemowych (jasne), bo własne jasne litery na jasnym polu w trybie ciemnym były niewidoczne.

## Zachowania kotka, animacje, łóżeczko
- Animacje to foldery z klatkami w %LOCALAPPDATA%\\DesktopCat\\Animations\\ (tworzone przy starcie, z README):
  idle, walk, sleep, carried oraz events\\event1..event5. Pusty folder = animacja nieużywana. Zmiany bez restartu.
  Opcjonalny animation.json: { "fps": 12, "loops": 2 }.
- Stany: stoi (idle w pętli), spaceruje (walk), śpi (sleep), jest niesiony (carried, przy przeciąganiu myszką),
  animacja zdarzenia (losowa niepusta z event1..5, co jakiś czas podczas stania w miejscu).
- Co 20-60 s planista losuje: drzemka (gdy minął czas), animacja zdarzenia (35%), albo spacer.
- Łóżeczko dla kota: obiekt na pulpicie (przeciągalny, pamiętany). Kotek co 12-25 min idzie do niego i śpi 40-120 s.
  Można wybrać łóżeczko z wbudowanej biblioteki albo przywrócić rysowane domyślne.
- Fence'e: półprzezroczyste tło (suwak 0-85% w ustawieniach), wyszukiwarka plików w rozwiniętym fence'u,
  płynna animacja zwijania/rozwijania, zmiana rozmiaru za krawędzie i rogi.
- Warstwy okien pulpitu: fence'e < łóżeczko < kotek (wszystkie pod oknami aplikacji).

## Arkusze sprite'ów (kupione paczki animacji)
- Do folderu animacji (np. Animations\\idle\\) wystarczy skopiować JEDEN plik arkusza, np. Idle.png 384x64:
  poziomy pasek kwadratowych klatek (szerokość klatki = wysokość pliku) jest rozpoznawany automatycznie (tu 6 klatek 64x64).
  Puste klatki na końcu są pomijane.
- Inny układ (kilka wierszy, nie-kwadratowe klatki): animation.json z frameWidth/frameHeight (lub columns/rows) oraz row.
- Pixel art: klatki do 128 px wysokości są skalowane bez wygładzania (ostre piksele); wyłączenie: "pixelated": false.
- Kierunek: "facing": "left", gdy postać na klatkach patrzy w lewo (spacer odbija obraz poprawnie w obu kierunkach).
- Rozmiar kotka: suwak w ustawieniach (domyślnie 128 px = 2x dla klatek 64x64).

## Biblioteka animacji i okno Personalizacja
- Folder Library\\ w projekcie (idle, walk, sleep, carried, events, beds) jest wbudowywany w program przy budowaniu.
  Wrzuć tam wszystkie animacje i obrazki łóżek PRZED `dotnet publish`. Opis: Library\\README.txt.
- Okno Personalizacja (menu kotka, zasobnik, Ustawienia): zakładki Zachowanie (suwaki: rozmiar, prędkość, częstotliwość
  aktywności, zdarzeń i snu, długość snu), Animacje (wybór animacji dla 9 miejsc z animowanym podglądem) i Łóżeczko
  (siatka łóżek z podglądem razem z kotkiem i suwakiem pozycji).
- Wybrana animacja jest kopiowana do %LOCALAPPDATA%\\DesktopCat\\Animations\\<miejsce>\\, wybrane łóżeczko do bed.png.
  Przy pierwszym uruchomieniu program ustawia domyślnie po jednej animacji dla idle/chód/sen/noszenie i pierwsze łóżeczko.
- Warstwy okien: po KAŻDEJ zmianie kolejności okien pulpitu układ jest naprawiany (kotek nad łóżeczkiem nad fence'ami).

## Imię, dymki, tempo snu, łóżeczko (kolejne zmiany)
- Imię kotka: pytanie przy pierwszym uruchomieniu, zmiana w menu kotka/zasobnika ("Imię kotka…") i w Personalizacji.
  Po najechaniu kursorem nad kotkiem pojawia się etykieta (ciemne, lekko przezroczyste tło, biały napis).
- Dymki z "meoow" (i innymi dźwiękami, osobne listy dla snu i chodu) co ok. 45 s na 2,6-4,2 s, na północny wschód od głowy kotka;
  suwak w Personalizacji (0 = wyłączone).
- Animacje zdarzeń odtwarzają się w pętli 5-7 razy (losowo), chyba że animation.json ma jawne "loops".
- Animacja snu gra z tempem 50% (suwak "Tempo animacji snu").
- Łóżeczko: osobny suwak rozmiaru oraz pozycja kotka w poziomie i pionie; podgląd pokazuje kotka śpiącego w łóżeczku.
- Domyślne animacje (idle, chód, sen, noszenie) i łóżeczko z biblioteki ustawiają się przy KAŻDYM starcie, jeśli miejsce jest puste
  i użytkownik go świadomie nie wyczyścił.
