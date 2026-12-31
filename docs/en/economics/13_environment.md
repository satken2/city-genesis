# 13. Environment

## 13.1. Living environment

The living environment describes how suitable land is for households. A parcel's living environment multiplier is its household location multiplier. Alongside rent and travel convenience, it affects housing choices ([districts and parcels](04_districts-and-parcels.md), [real estate](06_real-estate.md)). Building quality can make homes in the same area differ in comfort.

## 13.2. Environmental factors

| Factor | Meaning |
| --- | --- |
| Noise | Sound from traffic, facility activity, and airport flights |
| Air pollution | Exhaust, odors, dust, and other contamination from traffic and facilities |
| Public safety | Local safety; operating police stations mitigate deterioration within their coverage area up to a cap |
| Sunlight | Exposure affected by shadows from surrounding buildings and crowding within dwellings |
| Nature | How much forest remains nearby, and how many parks with green space there are |
| Area reputation | How close a place is to things people like or dislike just for being there |

Noise, air pollution, public safety, and area reputation effects spread beyond individual parcels. Residential and industrial placement, congestion, and density shape local living conditions.
Forest is lost when land is developed. Nature counts the parts of scattered tree regions that remain undeveloped, plus parks; individually placed trees are not counted ([terrain props](../geometries/M_terrain-props.md)). Temporary use parcels are treated as undeveloped until a building stands on them, so the forest remains while they are vacant.

Area reputation represents feelings alone, separate from actual harm or benefit such as noise, odors, or crime. Even when they cause no harm, people avoid living near nuclear power plants, slums, and ruins, and they prefer to live near landmarks, parks, and places where high-income residents gather. It does not depend on a facility's size or activity, and stays the same while a facility is under construction or suspended. Unlike the other factors, it can be positive or negative, and 0 means neither.

## 13.3. Sanitation

Insufficient sewage treatment or waste collection worsens sanitation and harms residents' health and satisfaction as well as tourists' satisfaction. Effects accumulate over time, and recovery takes time even after supply is restored. Medical care supports recovery but cannot replace sewage treatment or waste management.

At a landfill, the garbage taken in piles up and the terrain itself becomes a gentle hill. The hill remains after the facility disappears, affecting the landscape and future land use.

## 13.4. Effects on daily life

Noise, public safety, sunlight, and nature affect comfort; air pollution and sanitation affect health. In addition, public safety and sanitation not only at homes and hotels but also at places visited for commuting, school, shopping, and sightseeing affect resident health and both resident and tourist satisfaction. Living or staying in a place with a bad area reputation also lowers satisfaction. The living environment influences housing choices, quality of life, and mortality risk ([scores and achievements](16_scores-and-achievements.md), [households](07_households.md), [tourism](20_tourism.md)).

