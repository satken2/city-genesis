# 11. Consumption

Households obtain goods and services for daily life through the product market. Consumption depends on household funds, prices, and the city's supply capacity.

## 11.1. Consumption budget

Discretionary income (`discretionary_income`) represents the budget a household can spend in the market. The budget is based on income, plus a small part of any savings beyond the household's basic security. It never exceeds the cash on hand after rent and that basic security are set aside. Self-provision covers some minimum needs that cannot be purchased ([product market](09_product-market.md)).

## 11.2. Demand categories

Demand has three tiers according to priority in daily life.

| Tier | Meaning |
| --- | --- |
| `DEMAND_TIER1` | Necessities |
| `DEMAND_TIER2` | Ordinary consumer goods |
| `DEMAND_TIER3` | Entertainment and luxuries |

Households prioritize basic needs and expand consumption as resources permit. Demand depends on household size, age, health, and available leisure.

A household's standard of living (income tier) shows how far its income reaches along the cost of living. A household whose income falls short of the minimum cost of living is 0, one that reaches it is 1, one that can fully meet its necessities is 2, and one that can also fully meet ordinary consumer goods is 3.

## 11.3. Satisfaction

Satisfaction measures how well needs for goods and services were met.

| Measure | Meaning |
| --- | --- |
| Nutrition (`satis_nutrition`) | Whether sufficient food is available |
| Healthcare (`satis_healthcare`) | Whether necessary medical care is received |
| Tourism experience (`satis_tourism`) | Whether tourism experience demand is met |
| Exercise (`satis_exercise`) | Whether residents get enough exercise |
| Entertainment and leisure (`satis_leisure`) | Whether entertainment and leisure can be enjoyed |
| Material well-being (`satis_wealth`) | Whether goods enriching daily life are available |

Nutrition, healthcare, and exercise affect health; entertainment and material well-being affect quality of life ([scores and achievements](16_scores-and-achievements.md)).

Exercise counts walking to work, school, and shops first, and residents get the rest at parks, sports parks, and community gymnasiums. Whatever is still missing is covered by paid fitness services.

## 11.4. Car use

Cars are treated as rentals with recurring costs. Households choose them by considering convenience and expense. Use requires funds and vehicle supply, and public transport convenience also affects the choice. Households can combine walking and [public transport](18_public-transport.md) for work, school, and shopping. Those with a car compare this option with driving for each destination and choose the less burdensome round trip.

