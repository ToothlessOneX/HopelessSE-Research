@echo off
setlocal enabledelayedexpansion
cd /d "%~dp0Data\PlanetDataFiles\Gaian"
set LOG=C:\tmp\gaian-join.log
echo Gaian join %DATE% %TIME% > "%LOG%"
set BAD=0
if exist "front.png" del "front.png"
copy /b "front.png.part00"+"front.png.part01"+"front.png.part02" "front.png" >> "%LOG%"
set H=
for /f "skip=1 tokens=* delims=" %%a in ('certutil -hashfile "front.png" SHA256') do if not defined H set H=%%a
set H=!H: =!
if /i "!H!"=="82d5de406678828a21c929e21a2dd000dcd9c949c42e5f4016dd621fe8055cfc" (echo OK front.png >> "%LOG%" & del "front.png.part00" "front.png.part01" "front.png.part02") else (echo BAD front.png got !H! >> "%LOG%" & set BAD=1)
if exist "front_mat.png" del "front_mat.png"
copy /b "front_mat.png.part00"+"front_mat.png.part01" "front_mat.png" >> "%LOG%"
set H=
for /f "skip=1 tokens=* delims=" %%a in ('certutil -hashfile "front_mat.png" SHA256') do if not defined H set H=%%a
set H=!H: =!
if /i "!H!"=="540c4117d84e38008b0cf805078cc1927468b7daaa0fd0287701c472b79ca901" (echo OK front_mat.png >> "%LOG%" & del "front_mat.png.part00" "front_mat.png.part01") else (echo BAD front_mat.png got !H! >> "%LOG%" & set BAD=1)
if exist "back.png" del "back.png"
copy /b "back.png.part00"+"back.png.part01"+"back.png.part02" "back.png" >> "%LOG%"
set H=
for /f "skip=1 tokens=* delims=" %%a in ('certutil -hashfile "back.png" SHA256') do if not defined H set H=%%a
set H=!H: =!
if /i "!H!"=="b5bcd3f917e7092ce4ea9ed892470daa8deb0e11217fa9bb1991f0019b275697" (echo OK back.png >> "%LOG%" & del "back.png.part00" "back.png.part01" "back.png.part02") else (echo BAD back.png got !H! >> "%LOG%" & set BAD=1)
if exist "back_mat.png" del "back_mat.png"
copy /b "back_mat.png.part00"+"back_mat.png.part01" "back_mat.png" >> "%LOG%"
set H=
for /f "skip=1 tokens=* delims=" %%a in ('certutil -hashfile "back_mat.png" SHA256') do if not defined H set H=%%a
set H=!H: =!
if /i "!H!"=="c535bccb245f1a38896c8656b0fd34bbaa94d7ff6deec91a83fe5790a2d8d4be" (echo OK back_mat.png >> "%LOG%" & del "back_mat.png.part00" "back_mat.png.part01") else (echo BAD back_mat.png got !H! >> "%LOG%" & set BAD=1)
if exist "left.png" del "left.png"
copy /b "left.png.part00"+"left.png.part01"+"left.png.part02" "left.png" >> "%LOG%"
set H=
for /f "skip=1 tokens=* delims=" %%a in ('certutil -hashfile "left.png" SHA256') do if not defined H set H=%%a
set H=!H: =!
if /i "!H!"=="d76cbb073a38ca92ee5695a058ac773f01cb61b4fd1b843177efde665bbec5a9" (echo OK left.png >> "%LOG%" & del "left.png.part00" "left.png.part01" "left.png.part02") else (echo BAD left.png got !H! >> "%LOG%" & set BAD=1)
if exist "left_mat.png" del "left_mat.png"
copy /b "left_mat.png.part00"+"left_mat.png.part01" "left_mat.png" >> "%LOG%"
set H=
for /f "skip=1 tokens=* delims=" %%a in ('certutil -hashfile "left_mat.png" SHA256') do if not defined H set H=%%a
set H=!H: =!
if /i "!H!"=="6cf408906243b875859b92da7e17447c3c0f75279fe2414c9dfe36738659a850" (echo OK left_mat.png >> "%LOG%" & del "left_mat.png.part00" "left_mat.png.part01") else (echo BAD left_mat.png got !H! >> "%LOG%" & set BAD=1)
if exist "right.png" del "right.png"
copy /b "right.png.part00"+"right.png.part01"+"right.png.part02" "right.png" >> "%LOG%"
set H=
for /f "skip=1 tokens=* delims=" %%a in ('certutil -hashfile "right.png" SHA256') do if not defined H set H=%%a
set H=!H: =!
if /i "!H!"=="d3b451834c7260d23a006447ed6a290efe7134870eb27546d043f86e9ab07746" (echo OK right.png >> "%LOG%" & del "right.png.part00" "right.png.part01" "right.png.part02") else (echo BAD right.png got !H! >> "%LOG%" & set BAD=1)
if exist "right_mat.png" del "right_mat.png"
copy /b "right_mat.png.part00"+"right_mat.png.part01" "right_mat.png" >> "%LOG%"
set H=
for /f "skip=1 tokens=* delims=" %%a in ('certutil -hashfile "right_mat.png" SHA256') do if not defined H set H=%%a
set H=!H: =!
if /i "!H!"=="13aca0327eefdc39ba7dc0e679662767d62716ce99e3f6066934a5c3a439aa0f" (echo OK right_mat.png >> "%LOG%" & del "right_mat.png.part00" "right_mat.png.part01") else (echo BAD right_mat.png got !H! >> "%LOG%" & set BAD=1)
if exist "up.png" del "up.png"
copy /b "up.png.part00"+"up.png.part01"+"up.png.part02" "up.png" >> "%LOG%"
set H=
for /f "skip=1 tokens=* delims=" %%a in ('certutil -hashfile "up.png" SHA256') do if not defined H set H=%%a
set H=!H: =!
if /i "!H!"=="9236a1d1a40c65b7a0306840fd6aaaf68c00d06d19b237ebcca081525bdf5a81" (echo OK up.png >> "%LOG%" & del "up.png.part00" "up.png.part01" "up.png.part02") else (echo BAD up.png got !H! >> "%LOG%" & set BAD=1)
if exist "up_mat.png" del "up_mat.png"
copy /b "up_mat.png.part00"+"up_mat.png.part01" "up_mat.png" >> "%LOG%"
set H=
for /f "skip=1 tokens=* delims=" %%a in ('certutil -hashfile "up_mat.png" SHA256') do if not defined H set H=%%a
set H=!H: =!
if /i "!H!"=="707d9b8c8cfea9a5fbc3b93821531182ab42f2744b3de82eebfc21c8cc26c530" (echo OK up_mat.png >> "%LOG%" & del "up_mat.png.part00" "up_mat.png.part01") else (echo BAD up_mat.png got !H! >> "%LOG%" & set BAD=1)
if exist "down.png" del "down.png"
copy /b "down.png.part00"+"down.png.part01"+"down.png.part02" "down.png" >> "%LOG%"
set H=
for /f "skip=1 tokens=* delims=" %%a in ('certutil -hashfile "down.png" SHA256') do if not defined H set H=%%a
set H=!H: =!
if /i "!H!"=="a782ed4fc7898e556a96f082a2b8b6de75dd64440b0a35cc445e01226c403318" (echo OK down.png >> "%LOG%" & del "down.png.part00" "down.png.part01" "down.png.part02") else (echo BAD down.png got !H! >> "%LOG%" & set BAD=1)
if exist "down_mat.png" del "down_mat.png"
copy /b "down_mat.png.part00"+"down_mat.png.part01" "down_mat.png" >> "%LOG%"
set H=
for /f "skip=1 tokens=* delims=" %%a in ('certutil -hashfile "down_mat.png" SHA256') do if not defined H set H=%%a
set H=!H: =!
if /i "!H!"=="a52aa0e26a92a3a07e4ff53671c1b1cb59881bbf73995e8225700b64ea1966ff" (echo OK down_mat.png >> "%LOG%" & del "down_mat.png.part00" "down_mat.png.part01") else (echo BAD down_mat.png got !H! >> "%LOG%" & set BAD=1)
if "%BAD%"=="0" (echo ALL JOINED >> "%LOG%" & echo Gaian: all maps joined and checked.) else (echo SOME FAILED >> "%LOG%" & echo Gaian: a map did not check out -- see C:\tmp\gaian-join.log)
pause
