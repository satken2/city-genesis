# 2. Agents

## 2.1. What is an agent?

An agent is the basic simulation unit that exchanges money and products. Households, shops, factories, schools, foreign trading partners, city government, and buildings are all agents. Each has funds, demand, supply, and employment, and trades through the product, labor, and real estate markets.

## 2.2. Agent categories

Agents have a broad `type` (`TYPE_*`) and a more specific `variant`.

| Category | Constant | Meaning |
| --- | --- | --- |
| City government | `TYPE_CITY` | The city's accounting entity; receives taxes and makes public expenditures |
| Household | `TYPE_HOUSEHOLD` | Income and consumption units to which citizens belong; tourists are also households ([households](07_households.md), [tourism](20_tourism.md)) |
| Trade hub | `TYPE_TRADE` | Trading partners outside the city, including ports and international freight stations |
| Standard facility | `TYPE_STANDARD` | Producers of goods and services, from shops, factories, and farms to power plants, hospitals, schools, and other public services |
| Shared building | `TYPE_BUILDING` | Buildings that rent space to other agents, including housing, offices, and commercial buildings |
| Open space | `TYPE_OPEN_SPACE` | Land uses without production or employment: parking, squares, parks, and [earthworks](04_districts-and-parcels.md) |
| Other | `TYPE_DEFAULT` | Accounting entities such as district representatives and [public transport lines](18_public-transport.md), and border checkpoints |

## 2.3. Entry and exit

### Agent spawning

Private agents spawn when conditions permit, without direct mayoral action. Households arise through independence, marriage, and immigration ([households](07_households.md)); shared buildings appear when a district lacks space for prospective occupants ([buildings](05_buildings.md)). Standard facilities enter when demand and profitability look promising.

### Agent exit

Standard facilities that remain unprofitable, and shared buildings with low occupancy, withdraw. Buildings pause (`STATUS_PAUSED`) and their tenants leave. Facilities without their own buildings settle their funds and are deleted ([finance](12_finance.md)). Public facilities do not pause because of profitability or utilization. Paused private buildings resume when demand for their space returns in the district.

## 2.4. Agent status transitions

| Status | Meaning |
| --- | --- |
| `STATUS_TEMPORARY` | A building is being placed and is unconfirmed; a standard facility without a building has entered and is awaiting premises |
| `STATUS_PENDING` | Placed, waiting for its start date (including an undetermined one) |
| `STATUS_SCHEDULED_CONSTRUCTION` | Start date reached; awaiting land acquisition or demolition of existing buildings |
| `STATUS_CONSTRUCTING` | Under construction; progress depends on construction services obtained |
| `STATUS_ACTIVE` | Operating |
| `STATUS_PAUSED` | Inactive; economic activity stops and tenants leave |
| `STATUS_SCHEDULED_DEMOLITION` | Scheduled for demolition |
| `STATUS_DEMOLISHING` | Being demolished |
| `STATUS_EMPTY` | Demolition or earthworks are complete; awaiting settlement |
| `STATUS_COLLAPSED` | Collapsed ruins |

Agents without buildings use only `STATUS_TEMPORARY`, `STATUS_ACTIVE`, and `STATUS_PAUSED` (for suspended public transport lines), and are deleted when they withdraw. The main building transitions are:

```mermaid
graph TD
STATUS_TEMPORARY --> STATUS_PENDING
STATUS_TEMPORARY --> STATUS_SCHEDULED_CONSTRUCTION
STATUS_PENDING <--> STATUS_SCHEDULED_CONSTRUCTION
STATUS_SCHEDULED_CONSTRUCTION --> STATUS_CONSTRUCTING
STATUS_CONSTRUCTING --> STATUS_ACTIVE
STATUS_ACTIVE <--> STATUS_PAUSED
STATUS_ACTIVE <--> STATUS_SCHEDULED_DEMOLITION
STATUS_PAUSED --> STATUS_SCHEDULED_DEMOLITION
STATUS_ACTIVE --> STATUS_COLLAPSED
STATUS_PAUSED --> STATUS_COLLAPSED
STATUS_COLLAPSED --> STATUS_SCHEDULED_DEMOLITION
STATUS_COLLAPSED --> STATUS_CONSTRUCTING
STATUS_SCHEDULED_DEMOLITION --> STATUS_DEMOLISHING
STATUS_DEMOLISHING --> STATUS_EMPTY
```

City works (public facility buildings and paths) have a start date, `construction_start_date`, and neither start nor progress before it. Before construction the status follows that date: `STATUS_PENDING` until it comes, then `STATUS_SCHEDULED_CONSTRUCTION`. A work stopped during construction stays `STATUS_CONSTRUCTING` and makes no progress until its resume date, keeping the progress made so far. The start date is 0 (now or running) or a future date, and `CONSTRUCTION_START_NEVER` means undetermined. The construction speed (`utilization_target`) sets how fast a work progresses; its total cost does not depend on the speed.

