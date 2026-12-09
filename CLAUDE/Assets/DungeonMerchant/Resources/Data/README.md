# 데이터테이블

게임의 조정용 숫자와 이름은 모두 이 폴더의 CSV 파일에 있다. 게임은 Play를 누를 때 이 파일들을 읽는다(`Scripts/Data.cs`). 값을 고친 뒤에는 Play를 다시 누르면 반영된다.

## 파일

| 파일 | 내용 | 한 줄이 뜻하는 것 |
| --- | --- | --- |
| `config.csv` | 낱개 설정값 (돈, 판매, 플레이어 몸, 빛, 적의 감각, 함정, 마차, 던전 생성) | 키 하나에 값 하나 |
| `item.csv` | 장물 종류 | 장물 한 종류 |
| `quest.csv` | 의뢰 (방 수, 장물·상자·시체·적·함정 수) | 의뢰 하나 |
| `race.csv` | 종족 배율과 특성 | 종족 하나 |
| `merc_star.csv` | 용병 성급 (값, 인간 기준 체력·속도·달리는 시간) | 성급 하나 |
| `monster.csv` | 적 종류별 수치 | 적 한 종류 |
| `grade.csv` | 장물 등급과 나올 확률 | 등급 하나 |
| `sale_curve.csv` | 부른 값에 따른 판매 확률 | 곡선 위의 점 하나 |

## 키 규칙

- 키는 모두 **영어 소문자와 밑줄**(`snake_case`)이다. 띄어쓰기·대문자·한글은 쓰지 않는다.
- 파일 이름은 단수형이다: `item.csv`, `quest.csv`.
- 첫 줄은 열 이름이다. 둘째 줄부터가 데이터다. `#`로 시작하는 줄은 건너뛴다.
- 줄을 가리키는 `id`는 **`테이블이름_이름`** 꼴이다: `item_ring`, `race_elf`, `monster_goblin`, `quest_outer`.
- `config.csv`의 키는 **`묶음.이름_단위`** 꼴이다: `player.walk_speed_mps`, `sale.quick_sell_pct`.
- 열 이름과 config 키의 끝에는 단위를 붙인다.

| 접미사 | 뜻 | 예 |
| --- | --- | --- |
| `_g` | 골드 | `cost_g`, `price_low_g` |
| `_kg` | 무게 | `weight_kg` |
| `_m` | 거리·길이(미터) | `height_m`, `see_dark_m` |
| `_mps` | 속도(초당 미터) | `walk_speed_mps` |
| `_mps2` | 가속도 | `gravity_mps2` |
| `_sec` | 시간(초) | `windup_sec` |
| `_deg` | 각도 | `view_half_angle_deg` |
| `_pct` | 백분율 (50은 50%) | `chance_pct`, `ask_pct` |
| `_mult` | 배율 (1은 그대로) | `hp_mult`, `size_mult` |
| `_weight` | 뽑기 가중치 (합이 100일 필요 없음. 0이면 안 나옴) | `floor_weight` |
| `_hex` | 색 (RRGGBB) | `color_hex` |
| `_ko` | 화면에 나오는 한글 | `name_ko`, `note_ko` |

- 참·거짓 열은 `is_` 또는 `has_`로 시작하고 값은 `1` 또는 `0`이다: `is_two_handed`, `has_big_ears`.
- 개수 열은 단위 없이 복수형으로 쓴다: `rooms`, `chests`, `goblins`.

## 고칠 때 알아둘 것

- **줄 추가**: `item.csv`, `quest.csv`, `race.csv`는 줄을 더하면 게임에 바로 나온다. `sale_curve.csv`도 점을 더할 수 있다(`ask_pct` 오름차순).
- **id를 바꾸면 안 되는 줄**: 코드가 이름으로 찾는 줄이다. `race_human`(기준 종족), `monster_goblin`·`monster_orc`·`monster_mimic`, `item_ring`·`item_plate`·`item_jar`(자동 점검용), `grade.csv`의 세 줄(순서대로 하품·보통·상급), `config.csv`의 모든 키.
- **줄 순서**: 장물·종족·성급은 순서가 곧 번호라서, 같이 하는 사람끼리 파일이 같아야 한다.
- **성급**: `merc_star.csv`는 인간 기준이다. 실제 용병의 체력은 `hp × race.hp_mult`, 속도는 `걷는 속도 × speed_mult(성급) × speed_mult(종족)`이다.
- **값이 정해지는 순서**: 기준가 = 등급별 값(`price_*_g`) × 상태(깨지는 물건·검) × 흔들림(`economy.price_swing_pct`). 부른 값 = 기준가 × 부른 비율. 팔릴 확률 = `sale_curve.csv`에서 부른 비율에 해당하는 값(점 사이는 곧게 잇는다).
- **엑셀로 고칠 때**: 저장 형식을 "CSV UTF-8(쉼표로 분리)"로 고른다. 그냥 "CSV"로 저장해도 한글은 읽히지만, 다른 프로그램에서 열면 깨져 보일 수 있다. 값 안에 쉼표를 쓰려면 엑셀이 알아서 따옴표로 감싼다.
- 키를 잘못 쓰거나 숫자 자리에 글자를 넣으면 Unity Console에 "데이터테이블 …"로 시작하는 빨간 오류가 뜨고, 그 값은 0으로 처리된다.

## 아직 코드에 남아 있는 것

은신처·가구·마을 건물의 모양과 치수, 화면 글귀, 소리는 코드에 있다.

## item.csv의 model 열

`model`에는 `Resources/Kit/` 안의 모형 파일 이름(확장자 없이, 예: `candle_triple`)을 적는다. 비워 두면 색칠한 상자로 보인다. 모형은 `size_*_m` 크기 안에 비율을 지켜 들어간다.

## room.csv

방 종류 표. `pick_weight`는 그 종류가 뽑힐 비율, `<가구>_weight`는 그 방의 벽 자리에 놓이는 가구 비율, `center_<이름>_weight`는 큰 방 한가운데 놓이는 것(pillar 기둥, table 긴 식탁, statue 석상, fire 모닥불)의 비율이다. 0이면 안 나온다.

## race.csv의 model 열

`model`은 `Resources/Kit/Chars/` 안의 캐릭터 모형 이름(Knight, Mage, Barbarian, Rogue), `model_tint_hex`는 모형 전체에 입히는 색조다(ffffff면 원래 색).

