# EarTrumpet Fork — Drag & Drop + Controle por Aba/PWA

Fork local/pessoal do [EarTrumpet](https://github.com/File-New-Project/EarTrumpet) com dois grandes recursos adicionados:

1. **Drag & Drop nativo de aplicativos** entre dispositivos de saída de áudio (tanto no **FullWindow** quanto no **Flyout expandido**), com clone translúcido animado e destaque visual no dispositivo de destino.
2. **Controle granular por aba e Web-App/PWA** em navegadores Chromium (**Vivaldi**, **Chrome**, **Edge**, **Brave** e **Opera**) via extensão MV3 + bridge WebSocket local (`127.0.0.1:47821`) — permitindo **mute**, **volume independente multiplicativo** e **drag & drop de saída (`setSinkId`) por aba/PWA** (ex.: separar o YouTube Music PWA do restante do Vivaldi).

> **Créditos ao projeto original:** EarTrumpet é criado e mantido por [File-New-Project](https://github.com/File-New-Project/EarTrumpet) (David Golden, Rafael Rivera, Dave Amenta e colaboradores). Toda a base de áudio WASAPI, UI e temas vem do repositório upstream.

---

## O que foi adicionado neste fork

### 1. Drag & Drop de aplicativos entre dispositivos
- Arraste qualquer app movível **pelo ícone** (`MuteButton`) no **FullWindow** ou no **Flyout expandido** (com mais de 1 dispositivo) e solte em qualquer área (cabeçalho ou lista de apps) de outro dispositivo.
- **Clone translúcido (`DragIconAdorner`):** segue o mouse com leve animação de entrada (*scale-in* + *fade*, respeitando `AnimationsEnabled` do Windows) e sombra sutil.
- **Ícone original esmaecido** (`Opacity = 0.35`) enquanto o arrasto está ativo, restaurado mesmo ao cancelar com `Esc`.
- **Feedback no destino (`DropHighlightBorder`):** borda e destaque suave integrados ao sistema de temas (`SystemAccent` / `HighContrast`).
- Liberação automática de captura (`Mouse.Capture(null)`) ao cruzar o limiar de arrasto — clique simples continua mutando/desmutando sem conflito.
- Reutiliza 100% do pipeline existente (`DeviceCollectionViewModel.MoveAppToDevice` → `IAudioPolicyConfigFactory.SetPersistedDefaultAudioEndpoint`).

### 2. Controle de áudio por aba/PWA (`BrowserExtension/` + Bridge local)
- **Extensão Chromium Manifest V3 (`BrowserExtension/`):**
  - **Descoberta automática** de abas e PWAs com áudio (`audible === true` ou `muted === true`, mantendo abas mutadas visíveis para desmutar).
  - **Mute nativo** via `chrome.tabs.update(tabId, { muted })` — funciona inclusive em players com DRM.
  - **Volume multiplicativo** via hook em `world: "MAIN"` (`all_frames: true`, `run_at: "document_start"`):
    - Intercepta `HTMLMediaElement.prototype.volume` sem brigar com o slider interno do site (`volume real = volume do site × volume do EarTrumpet`).
    - Intercepta `AudioNode.prototype.connect` / `disconnect` inserindo um `GainNode` mestre por `AudioContext` (passa `AudioParam` direto, ignora `OfflineAudioContext` e limpa `GainNode` sem uso).
    - Injeção sob demanda (`chrome.scripting.executeScript`) em abas/PWAs que já estavam abertos antes de carregar a extensão.
  - **Ícone dinâmico de status** na barra do navegador (`icons/`):
    - 🔴 Vermelho: desconectado
    - 🟡 Amarelo: conectando
    - 🟢 Verde: conectado ao EarTrumpet
  - **Auto-detecção do navegador** (`Automático` por padrão: Edge, Opera, Brave, Vivaldi via UA/`vivExtData`, fallback Chrome) com opção de override manual no popup.
  - **Isolamento multi-perfil (`instanceId`):** UUID único por instalação da extensão garantindo que múltiplos perfis do mesmo navegador não sobrescrevam abas nem troquem comandos.
  - **Persistência MV3:** conexão WebSocket hospedada em **Offscreen Document** (`offscreen.html` / `offscreen.js`) com ping de `15s` e reconexão automática.
- **Bridge WebSocket local no EarTrumpet (`DataModel/Browser/`):**
  - `TcpListener` em `IPAddress.Loopback` (`127.0.0.1:47821`) com handshake RFC 6455 manual — **zero admin**, **zero `urlacl`**, **zero dependências NuGet novas**.
  - Validação de `Origin` (`chrome-extension://` / `moz-extension://`), limite de payload (`256 KB`), limite de abas (`100` por instância), `favIconUrl` restrito a `https://` ou `data:image/` (máx. `64 KB`) e rejeição isolada de payloads inválidos sem derrubar outras conexões.
  - **Porta configurável dos dois lados** (`Configurações → Comunidade` no EarTrumpet e popup da extensão) com **restart atômico**: se a nova porta estiver ocupada, mantém o listener antigo funcionando e exibe erro visível nas Configurações + aviso `[Bridge!]` no tooltip do tray.
- **Sub-linhas compactas na UI:**
  - Sempre visíveis logo abaixo do processo do navegador (`vivaldi`, `chrome`, `msedge`, `brave`, `opera`), com `ScrollViewer` limitado a ~4 linhas (`MaxHeight="120"`) e rolagem do excedente.
  - Throttle de `40 ms` nos envios de `setVolume` com *trailing flush* garantindo que o valor final do slider sempre seja aplicado.

### 3. Drag & Drop por aba/PWA (`setSinkId`)
- Arraste o ícone de uma sub-linha de aba/PWA para qualquer outro dispositivo (reutilizando `DragIconAdorner` + `DropHighlightBorder`).
- Faz matching exato de `PKEY_Device_FriendlyName` com `enumerateDevices()`, tratando prefixos de função (`Padrão -`, `Default -`, `Comunicações -`, `Communications -`) e sufixos de transporte que o Chromium anexa no Windows (ex.: `(1532:0527)` USB `VID:PID` e `(Bluetooth)`).
- **Fluxo de permissão transparente (uma única vez por origem):**
  - Prioriza `navigator.mediaDevices.selectAudioOutput()` quando disponível (sem pedir microfone).
  - Se não existir e os `labels` vierem vazios, exibe um banner discreto em Shadow DOM fechado na aba explicando que o navegador pedirá permissão de microfone apenas para ler os nomes das saídas (encerrada imediatamente via `track.stop()`, sem gravar).
  - Ao conceder, reaplica automaticamente o dispositivo do arrasto original. Se negar, não fica repetindo o pedido em novos arrastos.
- **Feedback visual** na própria sub-linha (`✓` verde, `🔑` âmbar para permissão, `⚠` vermelho para erro/parcial) com tooltip detalhado.
- **Botão direito na sub-linha → `Voltar ao dispositivo padrão`** para resetar o sink da aba (`setSinkId("")`).
- Persistência de `tabSinks` por aba em `chrome.storage.session`.

---

## Como compilar

Requisitos: Visual Studio 2017+ (testado com VS 18 Community / MSBuild), Git for Windows, Windows 10 SDK e Developer Pack do .NET Framework (`v4.6.2` ou override para `v4.7.2`/`v4.8`).

```powershell
$msbuild = "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe"

# Restaurar pacotes (packages.config)
& $msbuild "EarTrumpet\EarTrumpet.csproj" /t:Restore /p:RestorePackagesConfig=true /p:SolutionDir="$PWD\" /p:Configuration=Debug /p:Platform=x86

# Compilar (ajuste TargetFrameworkVersion e ReferencePath se não tiver o pack 4.6.2 / SDK 10.0.16299.0)
& $msbuild "EarTrumpet\EarTrumpet.csproj" /t:Build /p:Configuration=Debug /p:Platform=x86 /p:TargetFrameworkVersion=v4.7.2 /p:ReferencePath="C:\Program Files (x86)\Windows Kits\10\UnionMetadata\10.0.26100.0" /v:minimal
```

O executável será gerado em `Build\Debug\EarTrumpet.exe`.

### Gerar instalador Windows (Inno Setup)

Com o [Inno Setup 6](https://jrsoftware.org/isinfo.php) instalado (`winget install JRSoftware.InnoSetup`):

```powershell
.\scripts\build-installer.ps1
```

Isso compila em `Release|x86`, assina `Build\Release\EarTrumpet.exe` (se o certificado `CN=Anddoom Dev` existir), gera `Build\Installer\EarTrumpetFork-Setup.exe` (incluindo a pasta `BrowserExtension/` e a opção **"Iniciar EarTrumpet Fork junto com o Windows"** em `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, sem exigir Admin) e assina também o instalador.

---

## Como instalar a extensão no navegador

1. Abra `vivaldi://extensions` (ou `chrome://extensions` / `edge://extensions` / `brave://extensions`).
2. Ative o **Modo do desenvolvedor**.
3. Clique em **Carregar sem compactação** e selecione a pasta `BrowserExtension/`.
4. Abra o `Build\Debug\EarTrumpet.exe` — o ícone da extensão ficará **verde** (conectado) e detectará automaticamente o navegador.
5. Para usar **drag & drop por aba** em um site que já estava aberto antes de carregar a extensão, dê **F5** na aba uma vez e arraste o ícone da sub-linha para o dispositivo desejado.

---

## Estrutura das alterações

| Arquivo | Descrição |
| --- | --- |
| `EarTrumpet/UI/Helpers/DragIconAdorner.cs` | Clone translúcido com animação leve compartilhado entre apps e abas |
| `EarTrumpet/UI/ViewModels/DeviceViewModel.cs` | `MoveAppToThisDevice` reutilizando `DeviceCollectionViewModel.MoveAppToDevice` |
| `EarTrumpet/UI/Views/AppItemView.xaml(.cs)` | Drag pelo ícone do app com fade do original e liberação de captura |
| `EarTrumpet/UI/Views/DeviceView.xaml(.cs)` | Drop de apps e abas com `DropHighlightBorder` |
| `EarTrumpet/DataModel/Browser/BrowserTabModels.cs` | DTOs e eventos (`BrowserTabInfo`, `BrowserSinkResultEventArgs`) |
| `EarTrumpet/DataModel/Browser/BrowserTabBridgeService.cs` | Servidor WebSocket RFC 6455 em `127.0.0.1` com `instanceId`, restart atômico e hardening |
| `EarTrumpet/UI/ViewModels/BrowserTabViewModel.cs` | Estado da aba, favicon seguro (`https`/`data:image`), throttle de `40 ms` e status do sink |
| `EarTrumpet/UI/Views/BrowserTabItemView.xaml(.cs)` | Sub-linha compacta com drag, ícone de status e menu `Voltar ao dispositivo padrão` |
| `EarTrumpet/UI/ViewModels/AppItemViewModel.cs` | Sincronização de `BrowserTabs` por `(InstanceId, TabId)` |
| `EarTrumpet/UI/ViewModels/FlyoutViewModel.cs` | Redimensionamento automático do Flyout ao alterar abas |
| `EarTrumpet/AppSettings.cs` | Configuração `BrowserBridgePort` (padrão `47821`) |
| `EarTrumpet/UI/ViewModels/EarTrumpetCommunitySettingsPageViewModel.cs` | Configuração e status/erro da porta nas Configurações |
| `EarTrumpet/UI/Views/SettingsWindow.xaml` | UI da porta e status em tempo real |
| `EarTrumpet/App.xaml(.cs)` | Startup/stop do bridge, `[Bridge!]` no tooltip do tray e `ScrollViewer` com `MaxHeight="120"` |
| `BrowserExtension/` | Extensão MV3 completa (`manifest.json`, `audio-hook.js`, `bridge-relay.js`, `offscreen.*`, `background.js`, `popup.*`, `icons/`) |

---

## Documentação e créditos do EarTrumpet original

- [Informações técnicas do EarTrumpet](./EarTrumpet/README.md)
- [Guia de compilação original](./COMPILING.md)
- [Changelog original](./CHANGELOG.md)
- [Política de privacidade](./PRIVACY.md)
- [Licença (MIT)](./LICENSE)
- Projeto upstream: [File-New-Project/EarTrumpet](https://github.com/File-New-Project/EarTrumpet)

---

## Windows SmartScreen / unsigned builds

Release builds from this fork are **not code-signed** with a publicly trusted
certificate, so Windows SmartScreen may warn about an unknown publisher when
running a downloaded `.exe`. This is expected for a personal fork.

If you build from source, the locally built executable usually runs without
warnings. If you want your own builds to be trusted on your machine, you can
sign them with a self-signed certificate, similar to a debug keystore on
Android:

1. Create a code-signing certificate:

   ```powershell
   $cert = New-SelfSignedCertificate -Type CodeSigningCert `
     -Subject "CN=Your Name Dev" `
     -CertStoreLocation Cert:\CurrentUser\My `
     -KeyExportPolicy Exportable
   $password = ConvertTo-SecureString "YOUR_PASSWORD" -AsPlainText -Force
   Export-PfxCertificate -Cert $cert -FilePath .\dev-signing.pfx -Password $password
   ```

2. Trust it on your machine (PowerShell as administrator):

   ```powershell
   Import-PfxCertificate -FilePath .\dev-signing.pfx `
     -CertStoreLocation Cert:\LocalMachine\Root -Password $password
   Import-PfxCertificate -FilePath .\dev-signing.pfx `
     -CertStoreLocation Cert:\LocalMachine\TrustedPublisher -Password $password
   ```

3. Sign the executable after building (or run `.\scripts\sign-local.ps1`):

   ```powershell
   signtool sign /fd SHA256 /f .\dev-signing.pfx /p YOUR_PASSWORD `
     /tr http://timestamp.digicert.com /td SHA256 EarTrumpet.exe
   ```

**Notes:**
- A self-signed certificate only removes warnings on machines where you imported it as trusted. It does not make the build trusted for anyone else.
- Keep your `.pfx` file and password out of the repository.
- Never import a certificate provided by someone else just to run a program.
- If you do not trust a downloaded build, build from source instead.
