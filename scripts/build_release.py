import os
import sys
import shutil
import subprocess
import zipfile
import re
import time

if sys.stdout.encoding != 'utf-8':
    try:
        sys.stdout.reconfigure(encoding='utf-8')
    except Exception:
        pass

def get_current_version(root):
    ver_path = os.path.join(root, "src", "RpgMacroStudio.Core", "Data", "VersionInfo.cs")
    if os.path.exists(ver_path):
        with open(ver_path, "r", encoding="utf-8") as f:
            m = re.search(r'CurrentVersion\s*=\s*"(.*?)"', f.read())
            if m:
                return m.group(1)
    return "3.1.3"

def main():
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    parent = os.path.dirname(root)
    release_dir = os.path.join(root, "release")
    dist_dir = os.path.join(parent, "RpgMacroStudio_Dist")
    ver = get_current_version(root)

    if os.path.exists(release_dir):
        shutil.rmtree(release_dir)
    os.makedirs(release_dir, exist_ok=True)

    data_dir = os.path.join(release_dir, "data")
    launcher_temp = os.path.join(release_dir, "_launcher_temp")
    os.makedirs(data_dir, exist_ok=True)
    os.makedirs(launcher_temp, exist_ok=True)

    print(f"=== [1] 본체 앱 dotnet publish 시작 (data/ 서브폴더 격리, v{ver}) ===")
    cmd_publish_app = [
        "dotnet", "publish",
        os.path.join(root, "src", "RpgMacroStudio", "RpgMacroStudio.csproj"),
        "-c", "Release",
        "-r", "win-x64",
        "--self-contained", "false",
        "-o", data_dir
    ]
    res = subprocess.run(cmd_publish_app, cwd=root, capture_output=True, text=True, encoding="utf-8")
    if res.returncode != 0:
        print("Publish failed! STDERR:\n", res.stderr)
        return False
    print("본체 앱 publish 완료 (data/ 격리 성공)!")

    print(f"=== [1-B] CLI 앱 (rpgmacro.exe) dotnet publish 시작 (data/ 공용 런타임 공유, v{ver}) ===")
    cmd_publish_cli = [
        "dotnet", "publish",
        os.path.join(root, "src", "RpgMacroStudio.Cli", "RpgMacroStudio.Cli.csproj"),
        "-c", "Release",
        "-r", "win-x64",
        "--self-contained", "false",
        "-o", data_dir
    ]
    res_cli = subprocess.run(cmd_publish_cli, cwd=root, capture_output=True, text=True, encoding="utf-8")
    if res_cli.returncode != 0:
        print("CLI publish failed! STDERR:\n", res_cli.stderr)
        return False

    # 루트에서 바로 `rpgmacro`를 호출할 수 있는 경량 래퍼 배치
    cli_cmd_path = os.path.join(release_dir, "rpgmacro.cmd")
    with open(cli_cmd_path, "w", encoding="utf-8") as cf:
        cf.write('@echo off\r\n"%~dp0data\\rpgmacro.exe" %*\r\n')
    print("CLI 앱 publish 및 루트 래퍼(rpgmacro.cmd) 배치 완료!")

    print(f"=== [2] 루트 런처 단일 파일 publish (v{ver}) ===")
    cmd_publish_launcher = [
        "dotnet", "publish",
        os.path.join(root, "src", "RpgMacroStudio.Launcher", "RpgMacroStudio.Launcher.csproj"),
        "-c", "Release",
        "-r", "win-x64",
        "--self-contained", "false",
        "-p:PublishSingleFile=true",
        "-o", launcher_temp
    ]
    res_l = subprocess.run(cmd_publish_launcher, cwd=root, capture_output=True, text=True, encoding="utf-8")
    if res_l.returncode != 0:
        print("Launcher publish failed! STDERR:\n", res_l.stderr)
        return False

    launcher_exe = os.path.join(launcher_temp, "RpgMacroStudio.exe")
    root_launcher_exe = os.path.join(release_dir, "RpgMacroStudio.exe")
    shutil.copy2(launcher_exe, root_launcher_exe)
    shutil.rmtree(launcher_temp)
    print("루트 런처 배치 완료 (RpgMacroStudio.exe)!")

    print(f"=== [3] 릴리즈 바이너리 자체 테스트 (--test) 검증 ===")
    res_test = subprocess.run([root_launcher_exe, "--test"], capture_output=True)
    out_str = res_test.stdout.decode("utf-8", errors="replace")
    print("Test Return code:", res_test.returncode)
    if res_test.returncode != 0:
        print("Self-test failed on release binary!")
        print("STDOUT:\n", out_str)
        print("STDERR:\n", res_test.stderr.decode("utf-8", errors="replace"))
        return False
    print("Self-test passed (Return code: 0)!")

    cli_exe = os.path.join(data_dir, "rpgmacro.exe")
    print("=== [3-B] CLI 바이너리 (rpgmacro.exe) 버전 및 자체 테스트 검증 ===")
    res_cli_ver = subprocess.run([cli_exe, "--version"], capture_output=True)
    print("CLI Version:", res_cli_ver.stdout.decode("utf-8", errors="replace").strip())
    res_cli_test = subprocess.run([cli_exe, "test"], capture_output=True)
    if res_cli_ver.returncode != 0 or res_cli_test.returncode != 0:
        print("CLI verification failed!")
        print("STDOUT:\n", res_cli_test.stdout.decode("utf-8", errors="replace"))
        print("STDERR:\n", res_cli_test.stderr.decode("utf-8", errors="replace"))
        return False
    print("CLI verification passed (Return code: 0)!")

    # 릴리즈 패키지 정리: 불필요한 테스트 아웃풋 로그 등 삭제
    for r_dir, _, files in os.walk(release_dir):
        for f in files:
            if f.startswith("test_") or f.endswith(".log"):
                try:
                    os.remove(os.path.join(r_dir, f))
                except Exception:
                    pass

    if os.path.exists(dist_dir):
        try:
            shutil.rmtree(dist_dir)
        except Exception:
            subprocess.run(["taskkill", "/F", "/IM", "RpgMacroStudio.exe"], capture_output=True)
            time.sleep(0.5)
            shutil.rmtree(dist_dir, ignore_errors=True)
    os.makedirs(dist_dir, exist_ok=True)
    for item in os.listdir(release_dir):
        s = os.path.join(release_dir, item)
        d = os.path.join(dist_dir, item)
        if not item.endswith(".zip"):
            if os.path.isdir(s):
                shutil.copytree(s, d)
            else:
                shutil.copy2(s, d)
    print("RpgMacroStudio_Dist synchronized!")

    skip_zip = "--no-zip" in sys.argv or "--quick" in sys.argv
    if skip_zip:
        print("=== [5] ZIP 패키징 건너뜀 (--quick / --no-zip 모드) ===")
    else:
        print(f"=== [5] ZIP 패키징 (v{ver}) ===")
        zip_name = f"RpgMacroStudio_v{ver}_win-x64.zip"
        release_zip = os.path.join(release_dir, zip_name)
        parent_zip = os.path.join(parent, zip_name)

        # 기존 오래된 zip 파일 삭제
        for p in [release_zip, parent_zip]:
            if os.path.exists(p):
                os.remove(p)

        with zipfile.ZipFile(release_zip, "w", zipfile.ZIP_DEFLATED) as zf:
            for root_dir, dirs, files in os.walk(release_dir):
                for file in files:
                    if file.endswith(".zip"):
                        continue
                    full_path = os.path.join(root_dir, file)
                    rel_path = os.path.relpath(full_path, release_dir)
                    zf.write(full_path, arcname=rel_path)

        shutil.copy2(release_zip, parent_zip)
        print(f"ZIP created: {release_zip} ({round(os.path.getsize(release_zip)/(1024*1024), 2)} MB)")
        print(f"ZIP copied: {parent_zip}")

    print("=== [6] 배포 프로세스 완료 ===")
    return True

if __name__ == "__main__":
    assert main()
