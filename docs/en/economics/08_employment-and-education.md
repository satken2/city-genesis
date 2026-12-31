# 8. Employment and education

## 8.1. Employment

Employment belongs to individual citizens; each citizen has one workplace. Wages are paid by the workplace to the citizen's household. Facilities seek the labor needed for production, and citizens choose jobs considering wages and commuting burdens. Labor shortages and job openings also affect wages.

## 8.2. Skills and wages

Citizens have six skills. Required skills differ by industry.

| Constant | Skill |
| --- | --- |
| `SKILL_BASE` | General education |
| `SKILL_PHYSICAL` | Physical labor |
| `SKILL_OFFICE` | Office work |
| `SKILL_RETAIL` | Sales |
| `SKILL_TECHNOLOGY` | Science and technology |
| `SKILL_MEDICAL` | Medicine |

Wages are proportional to a worker's effective labor (the productive capacity determined by skill and working hours), and each facility has a single wage per unit of effective labor (wage rate).

Skills have boundaries that only education can cross, and skills place workers in uneducated, standard, or highly skilled tiers. Work experience raises skills only up to the next boundary; advancing to a higher tier requires education.

## 8.3. Headcount and effective labor

A facility's employment quota (`quota`) and employed labor (`total_labor`) measure effective labor, rather than people. Skills and working hours change the productive contribution of the same headcount. Education therefore improves the city's productive capacity.

Staffed public facilities include a reserve in their employment quotas to cover departures. Facilities that require advanced skills also recruit extra specialists within that quota. An unfilled reserve alone does not reduce planned output as long as the facility has enough labor to operate.

Public facility employment is also constrained by city budgets. Longer scheduled hours increase labor but reduce leisure and burden health ([budgets](15_budgets.md), [scores and achievements](16_scores-and-achievements.md)).

## 8.4. Education

Education develops skills and broadens the kinds of work citizens can perform. Basic education provides foundations for many jobs. Higher education develops specialist skills in citizens with basic education, allowing them to become highly skilled. Work experience has limits, so schools and universities are needed at their respective stages.

Schools are standard facilities (`TYPE_STANDARD`) that supply education (`PRODUCT_EDUCATION`). Citizens need an age-appropriate school that they can reach and that has capacity. The upper age for school (the graduation age) is a city policy: lowering it reduces the school capacity the city needs, but children spend fewer years learning. Players allocate university admissions by major, choosing which specialist fields the city develops.

Highly skilled workers are normally developed through local higher education. Universities take time to produce graduates, so healthcare and advanced industries need education planned ahead. See [households](07_households.md) for immigration.

## 8.5. Highly skilled workers

A highly skilled worker has reached a set level in office work, sales, science and technology, or medicine, the skills offered as university majors. General education and physical labor have no highly skilled tier. Citizens reach this level by studying a specialty at university after basic education. Work experience alone is insufficient. A shortage of specialists in the relevant field limits output at facilities such as hospitals and advanced factories. Adding general workers cannot replace those specialists.

Public facilities plan production based on recent specialist staffing levels to prevent sharp drops in supply during temporary vacancies. Planned output falls gradually if vacancies persist and takes time to recover after they are filled.

