# Compila iPhone Mirror Pro en Release x64.
# Requisitos: .NET SDK 10, Python 3.11 x64 (con el lanzador py), compilador MSVC x64, Windows SDK 10.0.26100, CMake y Ninja en el PATH
# (abre "x64 Native Tools Command Prompt" y ejecuta desde ahi: powershell -File compilar.ps1).
# -Salida: carpeta de trabajo. Usa una ruta corta. -Iscc: ruta de ISCC.exe para crear el instalador.
param([string]$Salida = "$env:TEMP\imp", [string]$Iscc = "", [string]$UsbDk = "")
$ErrorActionPreference = 'Stop'
function Paso($n, [scriptblock]$b) { Write-Host "== $n"; $global:LASTEXITCODE = 0; & $b; if ($LASTEXITCODE) { throw "$n fallo con codigo $LASTEXITCODE" } }
$r = $PSScriptRoot; $app = "$Salida\app"
New-Item -ItemType Directory -Force "$Salida\motor", "$Salida\drv" | Out-Null
# Se compila desde una copia en ruta corta: el compilador no admite rutas de mas de 260 caracteres.
Paso 'Copiar motor' { robocopy "$r\motor" "$Salida\src" /MIR /NFL /NDL /NJH /NJS /NP; if ($LASTEXITCODE -lt 8) { $global:LASTEXITCODE = 0 } }
Paso 'Motor (configurar)' { cmake -S "$Salida\src" -B "$Salida\motor" -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_CXX_COMPILER=cl }
Paso 'Motor (compilar)' { cmake --build "$Salida\motor" --parallel }
Paso 'Controlador' { cl /nologo /std:c++20 /O2 /MT /EHsc /W4 /utf-8 /DUNICODE /D_UNICODE "/Fo$Salida\drv\\" "/Fe$Salida\drv\IMPDriver.exe" "$r\src\Driver\IMPDriver.cpp" /link /MANIFEST:EMBED "/MANIFESTUAC:level='asInvoker' uiAccess='false'" }
Paso 'Aplicacion' { dotnet publish "$r\src\App\iPhoneMirrorPro.csproj" -c Release -nologo -v q -p:Platform=x64 --self-contained true -p:PublishReadyToRun=true --artifacts-path "$Salida\net" -o $app }
# Ayudante de control con el ratón: Python y sus bibliotecas en una carpeta propia.
$py = "$Salida\py\Scripts\python.exe"
if (-not (Test-Path $py)) { Paso 'Entorno de Python' { py -3.11 -m venv "$Salida\py" }; Paso 'Bibliotecas de Python' { & $py -m pip install -q --disable-pip-version-check --no-deps -r "$r\src\Control\requisitos.txt" } }
Paso 'Control con el raton' { & "$Salida\py\Scripts\pyinstaller.exe" --noconfirm --log-level ERROR --onedir --console --name IMPControl --distpath "$Salida\control" --workpath "$Salida\pyw" --specpath "$Salida\pyw" --collect-submodules pymobiledevice3.remote --collect-data pymobiledevice3 --recursive-copy-metadata pymobiledevice3 --exclude-module av --exclude-module pytun_pmd3 --exclude-module PIL --exclude-module IPython --exclude-module tkinter "$r\src\Control\control.py" }
# Sin __pycache__: guarda la ruta de la carpeta de compilación, con el nombre del usuario de Windows.
Get-ChildItem "$Salida\control\IMPControl" -Recurse -Directory -Filter __pycache__ | Remove-Item -Recurse -Force
robocopy "$Salida\control\IMPControl" "$app\Control" /MIR /NFL /NDL /NJH /NJS /NP | Out-Null; if ($LASTEXITCODE -ge 8) { throw 'No se pudo copiar Control' }
Copy-Item "$Salida\motor\src\Core\iPhoneMirror.Core.dll", "$r\motor\third_party\libusb\bin\x64\libusb-1.0.dll", "$Salida\drv\IMPDriver.exe" $app
# libusb-1.0.dll usa el runtime de Visual C++, que un Windows recién instalado no trae.
Copy-Item "$app\Control\_internal\VCRUNTIME140.dll" $app
New-Item -ItemType Directory -Force "$app\Licencias" | Out-Null
Copy-Item "$r\LICENSE" "$app\Licencias\GPL-3.0.txt"; Copy-Item "$r\motor\third_party\libusb\COPYING" "$app\Licencias\libusb-LGPL-2.1.txt"
Paso 'Licencias de Python' { & $py "$r\src\Control\licencias.py" "$app\Licencias\control-python.txt" }
Copy-Item "$r\AVISOS.md", "$r\motor\THIRD_PARTY_NOTICES.md", "$r\instalador\licencias\*" "$app\Licencias"; Copy-Item "$r\LEEME.md" $app
Paso 'Codigo fuente' { & "$env:SystemRoot\System32\tar.exe" -a -c -f "$app\codigo-fuente.zip" --exclude "src/App/obj" --exclude "src/App/bin" -C $r LICENSE LEEME.md AVISOS.md compilar.ps1 src/App src/Driver src/Control motor instalador }
if ($Iscc) { Paso 'Instalador' { & $Iscc /Qp "/DApp=$app" "/DUsbDk=$UsbDk" "/O$r\dist" "$r\instalador\iPhoneMirrorPro.iss" } }
Write-Host "Listo: $app\iPhoneMirrorPro.exe"
