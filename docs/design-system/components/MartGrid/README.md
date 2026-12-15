# MartGrid

CardMart's results: a paged grid of cells, each a card or a sealed booster's pack with a label and a "From $price" button.

- Game: `MartResults` / `MartCardPage` (`CareerScreen.Mart.cs`). Cells 128px wide, 12px apart; the picture 110×153 (`SmallCard`); label 14px `career-ink-dim` ("SET #12 · Foil"); a plain 16px button "From $x" as wide as the cell. Columns and rows fill the window (computed).
- Boosters (link "Boosters", search `is:booster`; a bare `s:<set>` shows that set's first): a booster cell shows the pack image where the card goes, trimmed of white margins and fitted inside 110×153; label "SET · Kind". The booster's page shows the pack in the 250×349 holder, "Sealed booster · Set (CODE) · released Month Year", and each seller's line of story in 15px italic `career-ink-dim` under the name.
- Card page: title 30px, tags 18px dim, "Sellers" 22px `mart-navy`, rows with name 20px, availability 18px `career-good`, price 22px `mart-blue` right-aligned in 110px, a primary 18px Buy (disabled when sold out or short of cash).
