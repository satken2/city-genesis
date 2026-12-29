# 16. Scores and achievements

## 16.1. Household quality of life

Household quality of life (`qol_score`) describes residents' lives along four dimensions.

| Dimension | Meaning |
| --- | --- |
| Material well-being | Access to clothing, appliances, luxuries, and other goods enriching daily life |
| Entertainment and leisure | Enjoyment of dining out, entertainment, and free time |
| Health | Healthy lives supported by nutrition, sanitation, and medical care |
| Comfort | Home size and quality, quiet, sunlight, public safety, and nearby nature |

Satisfaction depends on income, available products and services, and living conditions ([consumption](11_consumption.md), [environment](13_environment.md)). Poor public safety or sanitation at home or at places visited for work, school, and shopping also lowers overall satisfaction. Longer working hours increase labor but reduce leisure and burden health. Both economic output and daily life matter.

## 16.2. Governance score

Governance score (`city_score`) evaluates residents' lives across the city. It reflects household quality of life and city size, while accident casualties lower it. The accident deduction depends on the share of the population killed and is measured against the maximum score, so the governance score can become negative. Deaths from building collapses and fires stay in the score for a long time and fade gradually, while traffic deaths lower it only for that turn. Because scale affects the total, also consider the per-household evaluation when comparing living standards. Tourists' satisfaction with their trips is treated separately ([tourism](20_tourism.md)).

## 16.3. Goals

Goals are the objectives a scenario presents to the player. Some are targets to reach, such as a population or a number of facilities; others require keeping a state. Scenario authors write the conditions in a goal script, and goals appear in the order written. The core judges completion, and the front end displays the result with the current and target values being compared. These values are empty when a condition cannot be expressed as one comparison or the city has no value yet. A target stays complete once reached, while a state to keep becomes incomplete again when its condition stops being met.

Goals can have a completion message and a grant. Grants enter city government funds from outside the city and support development ([finance](12_finance.md)).

A scenario is cleared when all its goals are complete at the same time. Clearance records remain as player achievements and are not revoked if a goal later becomes incomplete. See [sessions and saves](../programs/sessions-and-saves.md) for scenarios and [UI foundations](../programs/ui-foundations.md) for statistics and text display.

