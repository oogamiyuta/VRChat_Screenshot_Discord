# VSD (VRChat_Screenshot_Discord)

[![Latest Release](https://img.shields.io/github/v/release/oogamiyuta/VRChat_Screenshot_Discord?label=release)](https://github.com/oogamiyuta/VRChat_Screenshot_Discord/releases)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10%20LTS-512BD4.svg)](https://dotnet.microsoft.com/)
[![BOOTH](https://img.shields.io/badge/BOOTH-%E7%84%A1%E6%96%99%E7%89%88%E3%81%82%E3%82%8A%20%2F%20Pro%20500%E5%86%86-fc4d50.svg)](https://booth.pm/ja/items/6396052)


[日本語](README.md) | [English](README.en.md) | [한국어](README.ko.md) | [简体中文](README.zh.md)

VRChat에서 찍은 스크린샷을 월드 이름과 함께 Discord로 자동 전송하는 Windows 도구입니다.

유료 Pro 버전 (연사 묶음 전송, 포럼 날짜별 스레드, 연월별 아카이브, VRChat 실행 감지에 의한 자동 감시, 로그 분석 Embed) 은 BOOTH에서 500엔에 판매 중입니다: https://booth.pm/ja/items/6396052

![VSD](icon/icon.png)

🎉 **BOOTH에서 배포 중!** 👉 [BOOTH 바로가기](https://yuta-vtuber.booth.pm/items/6396052)
📖 [매뉴얼](https://docs.google.com/document/d/14dMVd8EGtMno6WoyTJy1ply1nl4FLZevTR6Idnh23lc/edit?usp=sharing)

![스크린샷](https://github.com/user-attachments/assets/5729fc9b-1c1c-4d63-82a9-054650fd2dde)
![스크린샷](https://github.com/user-attachments/assets/2a3f53b8-c193-43fd-98a4-b69a24b09280)

## 기능

- 지정한 폴더(하위 폴더 포함)에 새 PNG가 추가되면 Discord Webhook으로 자동 전송
- VRChat 로그에서 월드 이름을 가져와 촬영 일시와 함께 Embed로 첨부
- 촬영 직후 아직 기록 중인 파일을 보내지 않도록, 기록 완료를 기다렸다가 전송
- 전송 대상 Webhook을 여러 개 등록하고 행마다 ON/OFF 전환 가능
- 10MB를 초과하는 이미지는 JPEG 변환·리사이즈로 Discord 첨부 상한에 맞게 자동 조정(압축 옵션 ON 시)
- 변환은 전송 시에만 이루어지는 임시 변환으로, 원본 스크린샷 파일은 변경되지 않습니다(변환 전후로 원본 파일이 그대로인지 자동 검증하고, 변경되었으면 전송하지 않습니다)
- 전송 대상마다 월드 이름 패턴과 인스턴스 유형(Public/Friends+/Friends/Invite+/Invite/Group)으로 자동 분배할 수 있습니다(전송 설정 탭. 규칙이 없는 대상은 항상 전송)
- 전송에 실패한 사진은 영속 재전송 대기열에 저장되며, 미게시 확실한 실패(429/연결 실패 등)는 자동 재전송, 게시 가능성이 있는 실패(5xx/타임아웃 등)는 중복 방지를 위해 수동 재전송
- Webhook URL은 Windows DPAPI로 암호화해 저장하고 화면에서는 마스크 표시(구 형식 평문 설정은 자동 이전)
- 전송 대상 프로필 저장·전환과 취소 유예가 있는 지연 전송(전송 설정 탭)
- UI 언어는 일본어·영어·한국어·중국어 지원
- 시작 시 GitHub에서 최신 버전을 확인해 알림

### 유료판(Pro) 기능

Pro 전용 기능은 짧은 시간에 찍은 연속 촬영을 하나의 게시물로 묶어 전송하는 기능, 포럼 채널에 날짜별 스레드로 게시하는 기능, 전송 성공한 사진을 연월별 폴더에 자동 아카이브하는 기능, VRChat 실행·종료를 감지해 감시를 자동으로 시작·중지하는 기능, VRChat 로그 분석으로 월드 ID와 동석자를 Embed에 첨부하는 기능입니다.

복수 Webhook으로의 동시 전송(행마다 ON/OFF)은 무료판에도 있습니다. 영속 재전송 대기열, Webhook URL의 DPAPI 암호화, 전송 대상 프로필 저장·전환, 지연 전송도 v1.4.0.0부터 무료판·유료판 공통 기능입니다(공개 중인 v1.3.2 무료판에는 포함되지 않습니다).

## 동작 환경

- Windows
- .NET 10 데스크톱 런타임(LTS)
- VRChat(월드 이름 취득을 위해 VRChat 로그가 존재해야 함)
- Discord 서버의 Webhook URL

개발 중인 버전은 1.4.0.0입니다(이 README의 기능 목록은 v1.4.0.0 내용입니다). 공개 중인 최신 버전은 v1.3.2입니다.

## 설치

1. [BOOTH](https://yuta-vtuber.booth.pm/items/6396052)에서 다운로드하여 ZIP 압축을 풉니다.
2. .NET 10 데스크톱 런타임이 없으면 Microsoft 공식 사이트에서 설치합니다.
3. `VRChat_Screenshot_Discord.exe`를 실행합니다.

MSI 설치 프로그램을 사용하는 경우, 자동 설치(`msiexec /i <MSI 파일> /qn`)에서는 시작 프로그램 등록 확인 대화 상자가 표시되지 않으며 등록도 되지 않습니다. 자동 설치 시 등록하려면 `ADDSTARTUP=1`을 추가하세요(등록하지 않으려면 `ADDSTARTUP=0`). `ADDSTARTUP=0`을 붙여 복구/재설치하면 기존 등록을 해제할 수 있으며, 제거 시에도 해당 에디션의 시작 프로그램 등록이 해제됩니다.

## 사용법

1. Discord에서 전송 대상 채널의 Webhook을 만듭니다(서버 설정 → 연동 → 웹후크 → 새 웹후크 → URL 복사).
2. VSD의 「Webhook 설정」 탭에 서버 이름과 Webhook URL을 등록하고 ON으로 합니다.
3. 메인 탭에서 VRChat 스크린샷 저장 폴더를 지정합니다.
4. 「감시 시작」을 누릅니다. 이후 그 폴더에 PNG가 추가될 때마다 Discord로 전송됩니다.

## FAQ·문제 해결

**Q. 이미지가 전송되지 않습니다.**
A. 「감시 시작」을 눌렀는지, Webhook URL이 올바른지, 전송 대상 행이 ON인지 확인하세요. 월드 이름을 취득할 수 없는 경우(VRChat 로그를 찾을 수 없는 경우)에는 전송되지 않습니다. VRChat을 한 번 실행해 월드에 들어간 뒤 다시 시도하세요.

**Q. 큰 이미지가 전송되지 않습니다.**
A. Discord 파일 크기 상한에 걸릴 수 있습니다. 「10MB 압축」을 ON으로 하면 상한을 초과하는 이미지를 압축해 전송합니다.

**Q. Webhook URL을 공개해도 되나요?**
A. 아니요. Webhook URL을 아는 사람은 누구나 그 채널에 게시할 수 있습니다. URL을 타인에게 알리지 말고, 유출된 경우 Discord에서 Webhook을 다시 만드세요.

## 라이선스

GPL-3.0([LICENSE](LICENSE) 참조)

## 면책

본 도구는 VRChat Inc. 및 Discord Inc.와 무관한 비공식 커뮤니티 도구입니다.
