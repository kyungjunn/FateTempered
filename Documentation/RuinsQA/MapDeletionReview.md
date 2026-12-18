# 공명의 유적 맵 에셋 정리 결과

2026년 12월 17일 · **맵 에셋 388개 삭제, 기존 맵 복원용 58개 보존**

검토 목록의 A·B·C에 해당하는 원본 파일 997.50 MiB와 연결된 .meta 파일 388개를 삭제했다. 메타 파일을 포함한 합계는 1,046,511,673바이트다. 실제 디스크 여유 공간은 파일시스템과 캐시 상태에 따라 달라질 수 있다.

## 정리 후 검증

- 정식 Map 의존성 113개와 빌드 씬 6개의 전체 의존성 681개가 정리 전과 일치한다. 남은 에셋 1,478개의 GUID와 직접 참조 관계도 동일하다.
- 에디터에서 누락 스크립트 0건, 스폰 위치 및 경로 검사 통과. 20초간 북쪽 경계까지 이동하면서 적 10마리 생성과 8마리 추격을 확인했다. NavMesh 이탈은 없었다.
- 1인 호스트 방에서 로비를 거쳐 전투에 진입하고 퇴장했다. 실제 2인 접속은 이번 검사 범위에 포함하지 않았다.
- [정리 후 플레이 기록](CleanupPlaytest.txt)과 [파일별 처리 결과](MapDeletionReview.csv)에 검증 내역을 기록했다.

## 처리 내역

| 분류 | 파일 수 | 원본 크기 | 판단 기준 |
| --- | ---: | ---: | --- |
| A · 삭제 완료 | 11 | 347.96 MiB | 프로젝트 내 직접 참조가 발견되지 않은 텍스처 |
| B · 삭제 완료 | 336 | 647.50 MiB | 데모 4개 및 미사용 프리팹·재질·모델과 그 의존 파일. 해당 묶음을 함께 정리함 |
| C · 삭제 완료 | 41 | 2.04 MiB | Build_20261216_144926_664 폴더에만 쓰이는 미리보기와 생성 파일 |
| D · 보존 완료 | 58 | 59.04 MiB | 기존 맵의 지형, 식생, 구형 NavMesh 등. 백업 씬에서 참조함 |

[파일별 상세 목록](MapDeletionReview.csv)에서 경로, 크기, 직접 참조한 파일, GUID를 확인할 수 있다.

## A · 삭제 완료 목록

| 크기 | 파일 |
| ---: | --- |
| 144.54 MiB | `Assets/Altar_Ruins_FREE/Art/Textures/Tree/Tree_Displacement.exr` |
| 129.26 MiB | `Assets/Altar_Ruins_FREE/Art/Textures/Ground/Ground_Displacement.exr` |
| 19.31 MiB | `Assets/Altar_Ruins_FREE/Art/Textures/Ground/Ground_AO.png` |
| 17.71 MiB | `Assets/Altar_Ruins_FREE/Art/Textures/Trim_Mossy/Trim_Sheet_Gloss.png` |
| 16.84 MiB | `Assets/Altar_Ruins_FREE/Art/Textures/Tree/Tree_Gloss.png` |
| 16.45 MiB | `Assets/Altar_Ruins_FREE/Art/Textures/Trim_Sheet/Trim_Sheet_Gloss.png` |
| 2.28 MiB | `Assets/Altar_Ruins_FREE/Art/Textures/Ground/Ground_Specular.png` |
| 0.74 MiB | `Assets/Polytope Studio/Lowpoly_Environments/Sources/Textures/PT_Generic_Tree_Leaves_01.png` |
| 0.46 MiB | `Assets/Altar_Ruins_FREE/Art/Textures/Old/Flag/Flag_Oppacity.png` |
| 0.37 MiB | `Assets/Polytope Studio/Lowpoly_Environments/Sources/Textures/PT_Fruit_Tree_Flowers_01.png` |
| 4.7 KiB | `Assets/Polytope Studio/Lowpoly_Village/Sources/Textures/PT_Medieval_Buildings_Texture_01mask2.png` |

## B · 묶음별 합계

| 범위 | 파일 수 | 원본 크기 |
| --- | ---: | ---: |
| Altar_Ruins_FREE의 미사용 파일 | 288 | 626.63 MiB |
| Polytope Studio의 미사용 파일 | 26 | 20.72 MiB |
| FinottiGames의 미사용 파일 | 22 | 0.14 MiB |

세 에셋 팩에서 정식 맵이 사용하는 파일은 모두 유지했다. 특히 `Trim_Sheet_Displacement.exr`는 정식 맵에서 참조한다. 최신 생성 폴더 `Build_20261217_000650_984`의 NavMesh, 지형, 재질도 유지한다.

## 검사 범위와 한계

Unity AssetDatabase에서 프로젝트 파일 1,866개와 빌드 씬 6개의 의존성을 조사했다. 세 에셋 팩, 맵 생성 폴더, 기존 Map의 NavMesh 폴더에 있는 575개 파일을 대조했다. 다른 에셋과 설정에서 참조하는 항목, 현재 맵과 최신 미리보기, 스크립트, 셰이더, 라벨 및 번들 지정 항목 등 129개는 목록에서 제외했다. 코드에 직접 쓰인 경로와 직렬화된 GUID도 확인했다.

실행 중 문자열을 조합해 불러오는 파일까지 모두 식별할 수는 없다. 표의 용량은 메타 파일을 제외한 원본 파일 기준이다. Git 이력, Unity 임포트 캐시와 빌드 용량 변화는 계산하지 않았다.
