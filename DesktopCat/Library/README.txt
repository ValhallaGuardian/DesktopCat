BIBLIOTEKA ANIMACJI I LOZECZEK
==============================

Przed zbudowaniem programu (dotnet publish) wrzuc pliki do ponizszych folderow. Wszystko z tego folderu zostanie
WBUDOWANE w program, a w oknie "Personalizacja" uzytkownik wybierze z tego swoje animacje i lozeczko.
Wybrany plik jest kopiowany do %LOCALAPPDATA%\DesktopCat\Animations\ (lozeczko: do %LOCALAPPDATA%\DesktopCat\bed.png).

  idle\      animacje stania w miejscu                       -> miejsce "Stanie w miejscu (idle)"
  walk\      animacje chodu / biegu                          -> miejsce "Chod / bieg"
  sleep\     animacje snu                                    -> miejsce "Sen"
  carried\   animacje noszenia (przeciaganie myszka)         -> miejsce "Noszenie"
  events\    animacje zdarzen: wrzuc ich TYLE, ILE CHCESZ;   -> 5 miejsc "Zdarzenie 1..5"
             uzytkownik wybierze z nich swoje 5 (kazde miejsce osobno)
  beds\      obrazki lozeczek (np. PNG 64x64)                -> wybor lozeczka

Format animacji (wszystkie sa wczytywane tak samo):
  - arkusz sprite'ow: jeden plik PNG z klatkami obok siebie (np. Idle.png 384x64 = 6 klatek 64x64) - rozpoznawany
    automatycznie, gdy klatki sa kwadratowe i ulozone w jednym wierszu;
  - nazwa pliku staje sie nazwa w liscie ("Sleeping_Cat.png" -> "Sleeping Cat").

Ustawienia pojedynczej animacji (opcjonalne): obok Nazwa.png wrzuc plik Nazwa.json, np.
  { "fps": 10, "loops": 1, "facing": "right" }
  fps      klatek na sekunde (1-60)
  loops    ile razy odtworzyc animacje zdarzenia
  facing   "left", jesli postac na klatkach patrzy w LEWO (wplywa na odbicie podczas chodu)
Dla arkuszy o innym ukladzie (kilka wierszy, nie-kwadratowe klatki):
  { "frameWidth": 64, "frameHeight": 64, "row": 1 }   (row liczone od 0)
  pozostale opcje: columns, rows, frames, pixelated - patrz Animations\README.txt (tworzony przy pierwszym uruchomieniu)

Uwaga: nazwy plikow w ramach jednego folderu powinny byc unikalne. Pliki .txt (jak ten) nie sa wbudowywane.
