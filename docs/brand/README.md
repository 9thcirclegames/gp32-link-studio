# GP32 Link Studio – icone

Tre livelli di dettaglio:
- 16–24 px: solo schermo con frecce
- 30–40 px: console semplificata, senza cavo
- 48 px e oltre: icona completa

## App impacchettata (MSIX)
Copia `Assets/*` nella cartella `Assets` del progetto. In `Package.appxmanifest`:

```xml
<uap:VisualElements ... Square150x150Logo="Assets\Square150x150Logo.png"
                        Square44x44Logo="Assets\Square44x44Logo.png">
  <uap:DefaultTile Wide310x150Logo="Assets\Wide310x150Logo.png" />
  <uap:SplashScreen Image="Assets\SplashScreen.png" />
</uap:VisualElements>
<!-- in <Properties> -->
<Logo>Assets\StoreLogo.png</Logo>
```
Nel manifest usa i nomi base: Windows sceglie da solo le varianti `scale-*` e `targetsize-*`.
Le varianti `altform-unplated` / `altform-lightunplated` servono per l'icona senza riquadro sulla barra delle applicazioni.

## App non impacchettata / icona della finestra
In `.csproj`:
```xml
<ApplicationIcon>Assets\AppIcon.ico</ApplicationIcon>
```
e nella finestra principale:
```csharp
AppWindow.SetIcon("Assets/AppIcon.ico");
```
`AppIcon.ico` contiene: 16, 20, 24, 32, 40, 48, 64, 256 px.
