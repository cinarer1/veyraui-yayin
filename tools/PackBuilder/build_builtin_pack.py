#!/usr/bin/env python3
"""Generates src/VeyraUI.Core/Packs/builtin.json (the built-in recognition rule pack).
Pure data: NO logos or third-party artwork. Edit the tables below and re-run."""
import json, os, sys

OUT = os.path.join(os.path.dirname(__file__), "..", "..", "src", "VeyraUI.Core", "Packs", "builtin.json")

# ---- categories (id -> (tr, en)) ------------------------------------------------------------
CATEGORIES = {
    "games": ("Oyunlar", "Games"), "design": ("Tasarım", "Design"), "office": ("Ofis", "Office"),
    "internet": ("İnternet", "Internet"), "development": ("Geliştirme", "Development"),
    "video-photo": ("Video ve fotoğraf", "Video and photo"), "utilities": ("Yardımcı araçlar", "Utilities"),
    "communication": ("İletişim", "Communication"), "media": ("Medya", "Media"), "hardware": ("Donanım", "Hardware"),
    "web-apps": ("Web uygulamaları", "Web apps"), "security": ("Güvenlik", "Security"),
}

# ---- publishers (id, name, aliases) ---------------------------------------------------------
PUBLISHERS = [
    ("adobe", "Adobe", ["Adobe Inc.", "Adobe Systems Incorporated", "Adobe Systems"]),
    ("microsoft", "Microsoft", ["Microsoft Corporation"]),
    ("google", "Google", ["Google LLC", "Google Inc."]),
    ("mozilla", "Mozilla", ["Mozilla Corporation", "Mozilla Foundation"]),
    ("opera", "Opera", ["Opera Software AS", "Opera Norway AS"]),
    ("brave", "Brave", ["Brave Software, Inc.", "Brave Software"]),
    ("vivaldi", "Vivaldi", ["Vivaldi Technologies AS"]),
    ("tor-project", "Tor Project", ["The Tor Project, Inc."]),
    ("browser-company", "The Browser Company", ["The Browser Company of New York"]),
    ("jetbrains", "JetBrains", ["JetBrains s.r.o."]),
    ("github", "GitHub", ["GitHub, Inc."]),
    ("git", "Git", ["The Git Development Community"]),
    ("docker", "Docker", ["Docker Inc."]),
    ("postman", "Postman", ["Postman, Inc."]),
    ("nodejs", "Node.js", ["Node.js Foundation", "OpenJS Foundation"]),
    ("python", "Python", ["Python Software Foundation"]),
    ("eclipse", "Eclipse Foundation", []),
    ("apache", "Apache Software Foundation", []),
    ("blender", "Blender Foundation", ["Blender Foundation"]),
    ("unity", "Unity", ["Unity Technologies ApS", "Unity Technologies"]),
    ("epic-games", "Epic Games", ["Epic Games, Inc.", "Epic Games Inc."]),
    ("godot", "Godot Engine", []),
    ("autodesk", "Autodesk", ["Autodesk, Inc."]),
    ("trimble", "Trimble", ["Trimble Inc."]),
    ("figma", "Figma", ["Figma, Inc."]),
    ("blackmagic", "Blackmagic Design", ["Blackmagic Design Pty. Ltd."]),
    ("obs-project", "OBS Project", []),
    ("gimp", "GIMP", ["The GIMP Team"]),
    ("krita", "Krita", ["Krita Foundation"]),
    ("inkscape", "Inkscape", ["Inkscape Project"]),
    ("serif", "Serif", ["Serif (Europe) Ltd", "Affinity"]),
    ("discord", "Discord", ["Discord Inc."]),
    ("whatsapp", "WhatsApp", ["WhatsApp Inc.", "WhatsApp LLC"]),
    ("slack", "Slack", ["Slack Technologies, Inc.", "Slack Technologies, LLC"]),
    ("zoom", "Zoom", ["Zoom Video Communications, Inc."]),
    ("signal", "Signal", ["Signal Messenger, LLC", "Signal Messenger"]),
    ("spotify", "Spotify", ["Spotify AB", "Spotify Ltd"]),
    ("videolan", "VideoLAN", []),
    ("musicbee", "MusicBee", []),
    ("plex", "Plex", ["Plex, Inc."]),
    ("kodi", "Kodi", ["XBMC Foundation", "Team Kodi"]),
    ("igor-pavlov", "Igor Pavlov", []),
    ("rarlab", "RARLAB", ["win.rar GmbH", "Alexander Roshal"]),
    ("voidtools", "voidtools", []),
    ("sharex", "ShareX", ["ShareX Team"]),
    ("skillbrains", "Skillbrains", []),
    ("rufus", "Rufus", ["Akeo Consulting", "Pete Batard"]),
    ("crystaldew", "Crystal Dew World", []),
    ("realix", "REALiX", ["Martin Malík - REALiX"]),
    ("cpuid", "CPUID", ["CPUID, Inc."]),
    ("techpowerup", "TechPowerUp", []),
    ("gen-digital", "Gen Digital", ["Gen Digital Inc.", "NortonLifeLock Inc.", "Piriform Software Ltd", "Avast Software s.r.o."]),
    ("malwarebytes", "Malwarebytes", []),
    ("logitech", "Logitech", ["Logitech, Inc.", "Logitech Inc."]),
    ("razer", "Razer", ["Razer Inc.", "Razer USA Ltd."]),
    ("steelseries", "SteelSeries", ["SteelSeries ApS"]),
    ("corsair", "Corsair", ["Corsair Memory, Inc.", "CORSAIR MEMORY, Inc."]),
    ("asus", "ASUS", ["ASUSTeK Computer Inc."]),
    ("msi", "MSI", ["Micro-Star International Co., Ltd."]),
    ("gigabyte", "Gigabyte", ["GIGA-BYTE TECHNOLOGY CO., LTD."]),
    ("nvidia", "NVIDIA", ["NVIDIA Corporation"]),
    ("amd", "AMD", ["Advanced Micro Devices, Inc."]),
    ("intel", "Intel", ["Intel Corporation", "Intel(R) Corporation"]),
    ("realtek", "Realtek", ["Realtek Semiconductor Corp."]),
    ("seiko-epson", "Epson", ["Seiko Epson Corporation"]),
    ("valve", "Valve", ["Valve Corporation"]),
    ("ubisoft", "Ubisoft", ["Ubisoft Entertainment"]),
    ("ea", "Electronic Arts", ["Electronic Arts, Inc.", "EA"]),
    ("riot", "Riot Games", ["Riot Games, Inc.", "Riot Games, Inc"]),
    ("blizzard", "Blizzard Entertainment", ["Blizzard Entertainment, Inc."]),
    ("gog", "GOG", ["GOG.com", "GOG sp. z o.o.", "GOG Sp. z o.o."]),
    ("roblox", "Roblox", ["Roblox Corporation"]),
    ("anydesk", "AnyDesk", ["AnyDesk Software GmbH"]),
    ("bluestacks", "BlueStacks", ["BlueStack Systems, Inc.", "BlueStack Systems", "now.gg, Inc."]),
    ("kingsoft", "Kingsoft", ["Kingsoft Corp.", "WPS SOFTWARE PTE. LTD.", "Kingsoft Office Software"]),
    ("geek-software", "geek software", ["geek software GmbH"]),
    ("jam-software", "JAM Software", []),
    ("monster", "Monster Notebook", ["Monster Notebook Inc.", "MonsterNotebook"]),
    ("nmap", "Nmap Project", ["Insecure.Com LLC"]),
    ("openrgb", "OpenRGB", []),
    ("planetvpn", "PlanetVPN", []),
    ("wallpaper-engine", "Wallpaper Engine", ["Wallpaper Engine Team"]),
    ("wemod", "WeMod", []),
    ("wiresock", "WireSock", ["WireSock Foundation"]),
    ("jrsoftware", "Inno Setup", ["jrsoftware.org"]),
    ("cheat-engine", "Cheat Engine", ["Cheat Engine EZ"]),
    ("rockstar", "Rockstar Games", []),
]

# ---- platforms ------------------------------------------------------------------------------
def C(f, o, v): return {"field": f, "op": o, "value": v}
def R(w, *conds): return {"weight": w, "all": list(conds)}

PLATFORMS = [
    dict(id="steam", name="Steam", publisherId="valve",
         rules=[R(.75, C("targetPath", "contains", "\\steamapps\\common\\"))],
         gameRules=[R(.9, C("urlScheme", "equals", "steam")),
                    R(.9, C("exeName", "equals", "steam.exe"), C("args", "regex", r"-applaunch\s+\d+")),
                    R(.75, C("targetPath", "contains", "\\steamapps\\common\\"))]),
    dict(id="epic-games", name="Epic Games", publisherId="epic-games",
         rules=[R(.55, C("targetPath", "contains", "\\epic games\\")), R(.55, C("iconPath", "contains", "\\epic games\\"))],
         gameRules=[R(.9, C("urlScheme", "equals", "com.epicgames.launcher")),
                    R(.6, C("kind", "equals", "url"), C("iconPath", "contains", "\\epic games\\"))]),
    dict(id="ubisoft-connect", name="Ubisoft Connect", publisherId="ubisoft",
         rules=[R(.75, C("targetPath", "contains", "\\ubisoft game launcher\\"))],
         gameRules=[R(.9, C("urlScheme", "equals", "uplay")), R(.9, C("urlScheme", "equals", "ubisoft-connect"))]),
    dict(id="ea-app", name="EA App", publisherId="ea",
         rules=[R(.7, C("targetPath", "contains", "\\ea games\\")), R(.7, C("targetPath", "contains", "\\electronic arts\\"))],
         gameRules=[R(.9, C("urlScheme", "equals", s)) for s in ("origin2", "origin", "link2ea", "eadesktop")]),
    dict(id="riot-games", name="Riot Games", publisherId="riot",
         rules=[R(.8, C("targetPath", "contains", "\\riot games\\"))],
         gameRules=[R(.9, C("args", "contains", "--launch-product="))]),
    dict(id="xbox", name="Xbox", publisherId="microsoft",
         rules=[R(.85, C("targetPath", "contains", "\\xboxgames\\"))],
         gameRules=[R(.9, C("url", "startsWith", "ms-xbl-"))]),
    dict(id="battle-net", name="Battle.net", publisherId="blizzard",
         rules=[R(.7, C("targetPath", "contains", "\\battle.net\\"))],
         gameRules=[R(.9, C("args", "regex", r'--exec="?launch')), R(.9, C("urlScheme", "equals", "battlenet"))]),
    dict(id="gog-galaxy", name="GOG Galaxy", publisherId="gog",
         rules=[R(.6, C("targetPath", "contains", "\\gog galaxy\\")), R(.8, C("targetPath", "contains", "\\gog games\\"))],
         gameRules=[R(.9, C("args", "contains", "/gameid=")), R(.9, C("urlScheme", "equals", "goggalaxy")),
                    R(.85, C("iconPath", "regex", r"goggame-\d+\.ico$"))]),
]

# ---- apps -----------------------------------------------------------------------------------
APPS = []
def app(id, name, pub, cat, exes=(), exe_re=(), product=(), file_contains=(), file_equals=(), path_contains=(),
        args_contains=(), installed=(), kind="program", platform=None, also=()):
    rules = []
    def add(w, cond): rules.append(R(w, cond, *also))
    for e in exes: add(.80, C("exeName", "equals", e))
    for e in exe_re: add(.80, C("exeName", "regex", e))
    for p in product: add(.85, C("product", "contains", p))
    for p in path_contains: add(.55, C("targetPath", "contains", p))
    for a in args_contains: add(.85, C("args", "contains", a))
    for i in installed: add(.60, C("installedName", "contains", i))
    for f in file_contains: add(.45, C("fileName", "contains", f))
    for f in file_equals: add(.50, C("fileName", "equals", f))
    APPS.append(dict(id=id, name=name, publisherId=pub, categoryId=cat, kind=kind, platformId=platform, rules=rules))

# Adobe
app("adobe-creative-cloud", "Adobe Creative Cloud", "adobe", "design", exes=["creative cloud.exe"], product=["creative cloud"], file_contains=["creative cloud"])
app("adobe-photoshop", "Adobe Photoshop", "adobe", "design", exes=["photoshop.exe"], product=["photoshop"], file_contains=["photoshop"])
app("adobe-illustrator", "Adobe Illustrator", "adobe", "design", exes=["illustrator.exe"], product=["illustrator"], file_contains=["illustrator"])
app("adobe-premiere-pro", "Adobe Premiere Pro", "adobe", "video-photo", exes=["adobe premiere pro.exe"], product=["premiere pro"], file_contains=["premiere"])
app("adobe-after-effects", "Adobe After Effects", "adobe", "video-photo", exes=["afterfx.exe"], product=["after effects"], file_contains=["after effects"])
app("adobe-lightroom-classic", "Adobe Lightroom Classic", "adobe", "video-photo", product=["lightroom classic"], path_contains=["lightroom classic"], file_contains=["lightroom classic"])
app("adobe-lightroom", "Adobe Lightroom", "adobe", "video-photo", product=["lightroom"], file_contains=["lightroom"], exes=["lightroom.exe"],
    also=[C("product", "notContains", "classic"), C("fileName", "notContains", "classic"), C("targetPath", "notContains", "classic")])
app("adobe-indesign", "Adobe InDesign", "adobe", "design", exes=["indesign.exe"], product=["indesign"], file_contains=["indesign"])
app("adobe-acrobat", "Adobe Acrobat", "adobe", "office", exes=["acrobat.exe"], product=["adobe acrobat"], file_contains=["acrobat"],
    also=[C("product", "notContains", "reader"), C("fileName", "notContains", "reader")])
app("adobe-acrobat-reader", "Adobe Acrobat Reader", "adobe", "office", exes=["acrord32.exe", "acrord64.exe"], product=["acrobat reader"], file_contains=["acrobat reader", "adobe reader"])
app("adobe-audition", "Adobe Audition", "adobe", "media", exe_re=[r"^adobe audition.*\.exe$"], product=["audition"], file_contains=["audition"])
app("adobe-animate", "Adobe Animate", "adobe", "design", exes=["animate.exe"], product=["adobe animate"], file_contains=["adobe animate"])
app("adobe-media-encoder", "Adobe Media Encoder", "adobe", "video-photo", exes=["adobe media encoder.exe"], product=["media encoder"], file_contains=["media encoder"])
app("adobe-dreamweaver", "Adobe Dreamweaver", "adobe", "development", exes=["dreamweaver.exe"], product=["dreamweaver"], file_contains=["dreamweaver"])
app("adobe-substance-3d", "Adobe Substance 3D", "adobe", "design", exe_re=[r"^adobe substance 3d.*\.exe$"], product=["substance 3d"], file_contains=["substance 3d"])
app("adobe-xd", "Adobe XD", "adobe", "design", exes=["adobe xd.exe"], product=["adobe xd"], file_contains=["adobe xd"])
# Microsoft
app("ms-word", "Microsoft Word", "microsoft", "office", exes=["winword.exe"], product=["microsoft word"], file_equals=["word"], file_contains=["microsoft word"])
app("ms-excel", "Microsoft Excel", "microsoft", "office", exes=["excel.exe"], product=["microsoft excel"], file_equals=["excel"], file_contains=["microsoft excel"])
app("ms-powerpoint", "Microsoft PowerPoint", "microsoft", "office", exes=["powerpnt.exe"], product=["microsoft powerpoint"], file_equals=["powerpoint"], file_contains=["microsoft powerpoint"])
app("ms-outlook", "Microsoft Outlook", "microsoft", "office", exes=["outlook.exe", "olk.exe"], product=["microsoft outlook"], file_equals=["outlook"])
app("ms-onenote", "Microsoft OneNote", "microsoft", "office", exes=["onenote.exe"], product=["onenote"], file_equals=["onenote"])
app("ms-access", "Microsoft Access", "microsoft", "office", exes=["msaccess.exe"], product=["microsoft access"], file_equals=["access"])
app("ms-teams", "Microsoft Teams", "microsoft", "communication", exes=["ms-teams.exe", "teams.exe"], product=["microsoft teams"], file_contains=["microsoft teams"], file_equals=["teams"])
app("ms-onedrive", "OneDrive", "microsoft", "utilities", exes=["onedrive.exe"], product=["onedrive"], file_equals=["onedrive"])
app("ms-visual-studio", "Visual Studio", "microsoft", "development", exes=["devenv.exe"], product=["visual studio"], file_contains=["visual studio"],
    also=[C("product", "notContains", "code"), C("fileName", "notContains", "code")])
app("ms-vscode", "Visual Studio Code", "microsoft", "development", exes=["code.exe"], product=["visual studio code"], file_contains=["visual studio code"], file_equals=["vs code"])
app("ms-365", "Microsoft 365", "microsoft", "office", file_contains=["microsoft 365"], product=["microsoft 365"])
app("ms-paint", "Paint", "microsoft", "design", exes=["mspaint.exe"], file_equals=["paint"])
app("ms-notepad", "Notepad", "microsoft", "utilities", exes=["notepad.exe"], file_equals=["notepad", "not defteri"])
app("ms-powertoys", "PowerToys", "microsoft", "utilities", exes=["powertoys.exe", "powertoys.settingsui.exe"], file_contains=["powertoys"])
app("ms-pc-manager", "Microsoft PC Manager", "microsoft", "utilities", exes=["pcmanager.exe"], file_contains=["pc manager"])
app("ms-edge", "Microsoft Edge", "microsoft", "internet", exes=["msedge.exe"], product=["microsoft edge"], file_contains=["microsoft edge"], also=[C("args", "notContains", "--app-id=")])
app("xbox-app", "Xbox", "microsoft", "games", exes=["xboxpcapp.exe", "gamingapp.exe"], file_equals=["xbox"], kind="launcher", platform="xbox")
# Google
app("google-chrome", "Google Chrome", "google", "internet", exes=["chrome.exe"], product=["google chrome"], file_contains=["google chrome"], also=[C("args", "notContains", "--app-id=")])
app("google-drive", "Google Drive", "google", "utilities", exes=["googledrivefs.exe"], file_contains=["google drive"])
app("google-earth", "Google Earth", "google", "media", exes=["googleearth.exe"], file_contains=["google earth"])
app("google-play-games", "Google Play Games", "google", "games", file_contains=["google play games"], kind="launcher")
app("android-studio", "Android Studio", "google", "development", exes=["studio64.exe", "studio.exe"], file_contains=["android studio"])
# Browsers
app("firefox", "Mozilla Firefox", "mozilla", "internet", exes=["firefox.exe"], product=["firefox"], file_contains=["firefox"], also=[C("targetPath", "notContains", "tor browser"), C("fileName", "notContains", "tor")])
app("opera", "Opera", "opera", "internet", exes=["opera.exe"], file_equals=["opera"], also=[C("targetPath", "notContains", "opera gx"), C("fileName", "notContains", "gx")])
app("opera-gx", "Opera GX", "opera", "internet", path_contains=["opera gx"], file_contains=["opera gx"])
app("brave", "Brave", "brave", "internet", exes=["brave.exe"], product=["brave"], file_equals=["brave"])
app("vivaldi", "Vivaldi", "vivaldi", "internet", exes=["vivaldi.exe"], file_equals=["vivaldi"])
app("tor-browser", "Tor Browser", "tor-project", "internet", path_contains=["tor browser"], file_contains=["tor browser"])
app("arc-browser", "Arc", "browser-company", "internet", exes=["arc.exe"], file_equals=["arc"])
# Development
for i, n, ex in [("intellij-idea", "IntelliJ IDEA", ["idea64.exe", "idea.exe"]), ("pycharm", "PyCharm", ["pycharm64.exe", "pycharm.exe"]),
                 ("webstorm", "WebStorm", ["webstorm64.exe"]), ("phpstorm", "PhpStorm", ["phpstorm64.exe"]),
                 ("jetbrains-rider", "JetBrains Rider", ["rider64.exe"]), ("clion", "CLion", ["clion64.exe"])]:
    app(i, n, "jetbrains", "development", exes=ex, file_contains=[n.lower()])
app("eclipse", "Eclipse", "eclipse", "development", exes=["eclipse.exe"], file_equals=["eclipse"])
app("netbeans", "NetBeans", "apache", "development", exes=["netbeans64.exe", "netbeans.exe"], file_contains=["netbeans"])
app("github-desktop", "GitHub Desktop", "github", "development", exes=["githubdesktop.exe"], file_contains=["github desktop"])
app("git-tools", "Git", "git", "development", exes=["git-bash.exe", "git-gui.exe"], file_contains=["git bash", "git gui"])
app("docker-desktop", "Docker Desktop", "docker", "development", exes=["docker desktop.exe"], file_contains=["docker desktop"])
app("postman", "Postman", "postman", "development", exes=["postman.exe"], file_equals=["postman"])
app("nodejs", "Node.js", "nodejs", "development", exes=["node.exe"], file_contains=["node.js"])
# Design / 3D / video
app("blender", "Blender", "blender", "design", exes=["blender.exe", "blender-launcher.exe"], file_equals=["blender"])
app("unity-hub", "Unity Hub", "unity", "development", exes=["unity hub.exe"], file_contains=["unity hub"])
app("unity-editor", "Unity Editor", "unity", "development", exes=["unity.exe"], file_contains=["unity 20", "unity editor"], also=[C("fileName", "notContains", "hub")])
app("unreal-engine", "Unreal Engine", "epic-games", "development", exes=["unrealeditor.exe", "ue4editor.exe"], file_contains=["unreal engine", "unreal editor"])
app("godot", "Godot", "godot", "development", exe_re=[r"^godot.*\.exe$"], file_contains=["godot"])
app("autocad", "Autodesk AutoCAD", "autodesk", "design", exes=["acad.exe"], product=["autocad"], file_contains=["autocad"])
app("maya", "Autodesk Maya", "autodesk", "design", exes=["maya.exe"], file_contains=["autodesk maya"])
app("3ds-max", "Autodesk 3ds Max", "autodesk", "design", exes=["3dsmax.exe"], file_contains=["3ds max"])
app("autodesk-fusion", "Autodesk Fusion", "autodesk", "design", exes=["fusion360.exe"], file_contains=["autodesk fusion", "fusion 360"])
app("sketchup", "SketchUp", "trimble", "design", exes=["sketchup.exe"], file_contains=["sketchup"])
app("figma", "Figma", "figma", "design", exes=["figma.exe"], file_equals=["figma"])
app("davinci-resolve", "DaVinci Resolve", "blackmagic", "video-photo", exes=["resolve.exe"], file_contains=["davinci resolve"])
app("obs-studio", "OBS Studio", "obs-project", "video-photo", exes=["obs64.exe", "obs32.exe"], file_contains=["obs studio"])
app("gimp", "GIMP", "gimp", "design", exe_re=[r"^gimp.*\.exe$"], file_contains=["gimp"])
app("krita", "Krita", "krita", "design", exes=["krita.exe"], file_equals=["krita"])
app("inkscape", "Inkscape", "inkscape", "design", exes=["inkscape.exe"], file_equals=["inkscape"])
app("affinity-photo", "Affinity Photo", "serif", "design", product=["affinity photo"], file_contains=["affinity photo"])
app("affinity-designer", "Affinity Designer", "serif", "design", product=["affinity designer"], file_contains=["affinity designer"])
app("affinity-publisher", "Affinity Publisher", "serif", "design", product=["affinity publisher"], file_contains=["affinity publisher"])
# Communication
app("discord", "Discord", "discord", "communication", exes=["discord.exe"], args_contains=["--processstart discord.exe"], file_equals=["discord"])
app("whatsapp", "WhatsApp", "whatsapp", "communication", exes=["whatsapp.exe"], file_equals=["whatsapp"])
app("slack", "Slack", "slack", "communication", exes=["slack.exe"], file_equals=["slack"])
app("zoom", "Zoom", "zoom", "communication", exes=["zoom.exe"], file_equals=["zoom", "zoom workplace"])
app("skype", "Skype", "microsoft", "communication", exes=["skype.exe"], file_equals=["skype"])
app("signal", "Signal", "signal", "communication", exes=["signal.exe"], file_equals=["signal"])
# Media
app("spotify", "Spotify", "spotify", "media", exes=["spotify.exe"], product=["spotify"], file_equals=["spotify"])
app("vlc", "VLC Media Player", "videolan", "media", exes=["vlc.exe"], file_contains=["vlc media player"])
app("musicbee", "MusicBee", "musicbee", "media", exes=["musicbee.exe"], file_equals=["musicbee"])
app("plex", "Plex", "plex", "media", exes=["plex.exe"], file_equals=["plex"])
app("kodi", "Kodi", "kodi", "media", exes=["kodi.exe"], file_equals=["kodi"])
app("netflix", "Netflix", None, "media", file_equals=["netflix"])
# Utilities / security
app("7zip", "7-Zip", "igor-pavlov", "utilities", exes=["7zfm.exe"], file_contains=["7-zip"])
app("winrar", "WinRAR", "rarlab", "utilities", exes=["winrar.exe"], file_equals=["winrar"])
app("everything", "Everything", "voidtools", "utilities", exes=["everything.exe"], file_equals=["everything"])
app("sharex-app", "ShareX", "sharex", "utilities", exes=["sharex.exe"], file_equals=["sharex"])
app("lightshot", "Lightshot", "skillbrains", "utilities", exes=["lightshot.exe"], file_equals=["lightshot"])
app("rufus", "Rufus", "rufus", "utilities", exe_re=[r"^rufus.*\.exe$"], file_contains=["rufus"])
app("crystaldiskinfo", "CrystalDiskInfo", "crystaldew", "utilities", exes=["diskinfo64.exe", "diskinfo.exe"], file_contains=["crystaldiskinfo"])
app("crystaldiskmark", "CrystalDiskMark", "crystaldew", "utilities", exes=["diskmark64.exe", "diskmark.exe"], file_contains=["crystaldiskmark"])
app("hwmonitor", "HWMonitor", "cpuid", "utilities", exe_re=[r"^hwmonitor.*\.exe$"], file_contains=["hwmonitor"])
app("hwinfo", "HWiNFO", "realix", "utilities", exes=["hwinfo64.exe", "hwinfo32.exe"], file_contains=["hwinfo"])
app("cpu-z", "CPU-Z", "cpuid", "utilities", exe_re=[r"^cpuz.*\.exe$"], file_contains=["cpu-z"])
app("gpu-z", "GPU-Z", "techpowerup", "utilities", exe_re=[r"^gpu-?z.*\.exe$"], file_contains=["gpu-z"])
app("ccleaner", "CCleaner", "gen-digital", "utilities", exes=["ccleaner64.exe", "ccleaner.exe"], file_contains=["ccleaner"])
app("malwarebytes", "Malwarebytes", "malwarebytes", "security", exes=["mbam.exe"], file_contains=["malwarebytes"])
app("norton", "Norton", "gen-digital", "security", file_contains=["norton"], product=["norton"])
app("anydesk", "AnyDesk", "anydesk", "utilities", exes=["anydesk.exe"], file_equals=["anydesk"])
app("cheat-engine", "Cheat Engine", "cheat-engine", "utilities", exe_re=[r"^cheat ?engine.*\.exe$"], file_contains=["cheat engine"])
app("wallpaper-engine", "Wallpaper Engine", "wallpaper-engine", "utilities", exes=["wallpaper32.exe", "wallpaper64.exe"], file_contains=["wallpaper engine"])
app("wemod", "WeMod", "wemod", "utilities", exes=["wemod.exe"], file_equals=["wemod"])
app("openrgb", "OpenRGB", "openrgb", "hardware", exes=["openrgb.exe"], file_equals=["openrgb"])
app("pinokio", "Pinokio", None, "utilities", exes=["pinokio.exe"], file_equals=["pinokio"])
app("pdf24", "PDF24", "geek-software", "office", exe_re=[r"^pdf24.*\.exe$"], file_contains=["pdf24"])
app("bluestacks", "BlueStacks", "bluestacks", "utilities", exes=["hd-player.exe"], exe_re=[r"^bluestacks.*\.exe$"], file_contains=["bluestacks"])
app("nmap-zenmap", "Nmap / Zenmap", "nmap", "utilities", args_contains=["zenmap"], file_contains=["zenmap", "nmap"])
app("planetvpn", "PlanetVPN", "planetvpn", "utilities", file_contains=["planetvpn"])
app("wps-office", "WPS Office", "kingsoft", "office", exes=["wps.exe", "wpsoffice.exe"], product=["wps office"], file_contains=["wps office"], also=[C("fileName", "notContains", "pdf")])
app("wps-pdf", "WPS PDF", "kingsoft", "office", file_contains=["wps pdf"])
app("epson-tools", "Epson software", "seiko-epson", "utilities", file_contains=["epson"])
# Hardware
app("logitech-g-hub", "Logitech G HUB", "logitech", "hardware", exes=["lghub.exe"], file_contains=["g hub"])
app("razer-synapse", "Razer Synapse", "razer", "hardware", exe_re=[r"^razer.*synapse.*\.exe$"], file_contains=["razer synapse"])
app("steelseries-gg", "SteelSeries GG", "steelseries", "hardware", exes=["steelseriesgg.exe"], file_contains=["steelseries gg"])
app("corsair-icue", "Corsair iCUE", "corsair", "hardware", exes=["icue.exe"], file_contains=["icue"])
app("asus-armoury-crate", "ASUS Armoury Crate", "asus", "hardware", exe_re=[r"^armourycrate.*\.exe$"], file_contains=["armoury crate"])
app("msi-center", "MSI Center", "msi", "hardware", exe_re=[r"^msi center.*\.exe$"], file_contains=["msi center"])
app("gigabyte-control-center", "Gigabyte Control Center", "gigabyte", "hardware", file_contains=["gigabyte control center"])
app("nvidia-app", "NVIDIA App", "nvidia", "hardware", exes=["nvidia app.exe"], product=["nvidia app"], file_contains=["nvidia app"])
app("amd-adrenalin", "AMD Software: Adrenalin Edition", "amd", "hardware", exes=["radeonsoftware.exe"], file_contains=["amd software"])
app("intel-graphics-software", "Intel Graphics Software", "intel", "hardware", product=["intel graphics software"], file_contains=["intel graphics software"])
# Game launchers (the launcher program itself, not games)
app("steam-client", "Steam", "valve", "games", kind="launcher", platform="steam", exes=["steam.exe"], file_equals=["steam"],
    also=[C("args", "notContains", "-applaunch")])
app("epic-games-launcher", "Epic Games Launcher", "epic-games", "games", kind="launcher", platform="epic-games", exes=["epicgameslauncher.exe"], file_contains=["epic games launcher"])
app("ubisoft-connect-client", "Ubisoft Connect", "ubisoft", "games", kind="launcher", platform="ubisoft-connect", exes=["upc.exe", "ubisoftconnect.exe"], file_contains=["ubisoft connect"])
app("ea-app-client", "EA app", "ea", "games", kind="launcher", platform="ea-app", exes=["eadesktop.exe", "ealauncher.exe"], file_equals=["ea", "ea app"])
app("riot-client", "Riot Client", "riot", "games", kind="launcher", platform="riot-games", exes=["riotclientservices.exe"], file_contains=["riot client", "riot istemcisi"],
    also=[C("args", "notContains", "--launch-product")])
app("battle-net-client", "Battle.net", "blizzard", "games", kind="launcher", platform="battle-net", exes=["battle.net.exe", "battle.net launcher.exe"], file_contains=["battle.net"],
    also=[C("args", "notContains", "--exec")])
app("gog-galaxy-client", "GOG Galaxy", "gog", "games", kind="launcher", platform="gog-galaxy", exes=["galaxyclient.exe"], file_contains=["gog galaxy"],
    also=[C("args", "notContains", "/gameid")])
# Browser web apps (PWAs). They are NOT "made by Google/Microsoft".
APPS.append(dict(id="chrome-web-app", name="Chrome web app", publisherId=None, categoryId="web-apps", kind="webapp", platformId=None,
                 rules=[R(.95, C("exeName", "equals", "chrome_proxy.exe"), C("args", "contains", "--app-id="))]))
APPS.append(dict(id="edge-web-app", name="Edge web app", publisherId=None, categoryId="web-apps", kind="webapp", platformId=None,
                 rules=[R(.95, C("exeName", "equals", "msedge_proxy.exe"), C("args", "contains", "--app-id="))]))

# --------------------------------------------------------------------------------------------
pack = {
    "schemaVersion": 1, "packId": "veyraui.builtin", "version": "2026.12.1", "minAppVersion": "0.1.0",
    "publishers": [dict(id=i, name=n, aliases=a) for i, n, a in PUBLISHERS],
    "platforms": [{k: v for k, v in p.items() if v is not None} for p in PLATFORMS],
    "categories": [dict(id=i, names={"tr": tr, "en": en}) for i, (tr, en) in CATEGORIES.items()],
    "apps": [{k: v for k, v in a.items() if v is not None} for a in APPS],
}
os.makedirs(os.path.dirname(OUT), exist_ok=True)
with open(OUT, "w", encoding="utf-8") as f:
    json.dump(pack, f, ensure_ascii=False, indent=1)
print(f"wrote {os.path.normpath(OUT)}: {len(pack['publishers'])} publishers, {len(pack['platforms'])} platforms, {len(pack['apps'])} apps, "
      f"{sum(len(a['rules']) for a in pack['apps'])} app rules")
