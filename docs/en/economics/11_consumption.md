# 11. Consumption

Households obtain goods and services for daily life through the product market. Consumption depends on household funds, prices, and the city's supply capacity.

## 11.1. Consumption budget

Discretionary income (`discretionary_income`) represents the budget a household can spend in the market. Households set rent aside and give priority to basic needs. The budget comes from average income after rent and a small share of savings above an emergency reserve. Households can also draw on that reserve to pay for essentials. Self-provision covers some minimum needs that cannot be purchased ([product market](09_product-market.md)).

## 11.2. Demand categories

Households choose how to meet needs such as meals and housework. For example, eating one of three daily meals out leaves two to prepare at home. Enjoying a meal out also reduces the need for other entertainment.

| Need | Options |
| --- | --- |
| Meals | Forage for plants and insects, cook from ingredients, use processed food, dine out, or choose fine dining |
| Clothing | Mend existing clothes or buy ordinary or luxury clothing |
| Housework | Do it at home, use appliances or a household robot, or hire a housekeeping service |
| Recovery | Allow time to recover, take medication, or see a doctor |
| Exercise | Walk on daily trips, use sports facilities, or visit a gym |
| Entertainment | Enjoy meals or exercise, use entertainment services, take part in marine leisure or tourism experiences, or use software |
| Status spending | Choose fine dining or luxury clothing, or buy jewelry |

Households weigh the extra cost against the time they can save and the enjoyment they can gain. Those with more money to spare and less free time are more likely to hire help or see a doctor to recover sooner. A long round trip to the hospital reduces the benefit of a visit.

When a chosen means cannot be obtained because it is sold out or the hospital cannot take more patients, the household chooses again without it partway through the same epoch's market. For example, visits it could not get are weighed again between taking medicine and waiting to recover naturally.

The entertainment target combines the usual amounts of the different activities. Households can switch unfilled orders to other forms of entertainment that still have supply. They can start with small amounts of marine leisure. They keep any money left after buying what they want. Products fall into three tiers. Households can choose products in a higher tier before buying everything in a lower tier.

| Tier | Meaning |
| --- | --- |
| `DEMAND_TIER1` | Necessities |
| `DEMAND_TIER2` | Ordinary consumer goods |
| `DEMAND_TIER3` | Entertainment and luxuries |

A household's standard of living (income tier) shows how far its income reaches along the cost of living. A household whose income falls short of the minimum cost of living is 0, one that reaches it is 1, one that can fully meet its necessities is 2, and one that can also fully meet ordinary consumer goods is 3.

Households pay for status spending out of average income left after rent and everyday purchases. Households in income tiers 0 and 1 never order luxuries, even if they have substantial savings. Tier 2 households buy them on special occasions. In tier 3, opportunities to buy them become more frequent as households have more income to spare. Fine dining and luxury clothing replace some ordinary meals and clothes.

The **Household plan** tab shows requirements or purchase targets for the next epoch and the contribution of each option. Entertainment and status spending show how much of a shared need each product covers, even when units differ. Fine dining contributes to meals, entertainment, and status spending. Its order counts once under meals. Independent needs such as water, electricity, and household goods appear separately. Cars and gasoline also appear in their own units.

Planned self-provision covers the part of a minimum requirement that the household can meet on its own if all orders arrive. Shortages can also force a household to provide for itself, so the tab shows actual quantities from the previous epoch separately. Foraging, mending clothes, collecting water, and handling sewage or waste at home take time. Free supplies provided by the starting settings take no such time. Households cannot supply their own electricity.

**View details** opens a separate window. Select a household condition to trace its links to the needs it affects. Select a need to see order quantities by option, then select an option to compare its extra cost with benefits such as time savings. You can also select options with zero orders.

## 11.3. Satisfaction

Satisfaction measures how well the goods and services actually obtained meet household needs. If no company can take a housekeeping order, the household does the work at home and gains no free time.

| Measure | Meaning |
| --- | --- |
| Nutrition (`satis_nutrition`) | Whether sufficient food is available |
| Healthcare (`satis_healthcare`) | Whether necessary medical care is received |
| Tourism experience (`satis_tourism`) | Whether tourism experience demand is met |
| Exercise (`satis_exercise`) | Whether residents get enough exercise |
| Entertainment and leisure (`satis_leisure`) | Whether entertainment and leisure can be enjoyed |
| Material well-being (`satis_wealth`) | Whether goods enriching daily life are available |

Nutrition, healthcare, and exercise affect health. Entertainment and material well-being affect quality of life ([scores and achievements](16_scores-and-achievements.md)).

Exercise counts walking to work, school, and shops first, and residents get the rest at parks, sports parks, and community gymnasiums. Whatever is still missing is covered by paid fitness services.

## 11.4. Car use

Cars are treated as rentals with recurring costs. Households choose them by considering convenience and expense. Use requires funds and vehicle supply, and public transport convenience also affects the choice. Households can combine walking and [public transport](18_public-transport.md) for work, school, and shopping. Those with a car compare this option with driving for each destination and choose the less burdensome round trip.

