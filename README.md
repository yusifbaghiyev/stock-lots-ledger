# Stock lots and three ledgers

This is the part of Hesab-Kitab that posts a sale. Hesab-Kitab is a stock and sales program for wholesale traders
that I built. The system is private, so this part is cut out to be read on its own. It has the domain classes, the
posting code, the PostgreSQL schema, the tests and a small HTTP host to try it with.

## The problem

A trader buys the same tea three times, at three prices and with three expiry dates. When 70 pieces are sold, the
program has to say which pieces left the shelf and what exactly they cost. An average price cannot say that.

One sale also changes three things at once: the stock, what the customer owes and the cash box. They must never
disagree, also when two people sell the last box at the same moment or someone presses "post" twice. And a mistake
has to be undone without erasing what happened.

## The rules

- Every receipt line becomes a lot: a quantity, its own unit cost and its own expiry date. The product itself has no
  purchase price.
- A sale takes from the lot that expires first. Lots without a date go last, and between equal dates the oldest
  receipt goes first. One line may take from several lots, and only from lots received by the sale's date.
- A take costs the quantity times the lot's unit cost, rounded. The take that empties a lot costs whatever is left
  of it, so the takes of one lot add up to exactly what was paid for it.
- There are three ledgers: stock movements, counterparty entries and money entries. A posting writes its rows to all
  of them in one transaction, or it writes nothing.
- Ledger rows are only added. A trigger in the database refuses to update, delete or truncate them.
- What a lot still holds, a counterparty's balance and an account's balance are stored, but each is only the sum of
  its ledger rows and changes only together with a row.
- A counterparty has one signed balance: above zero they owe us, below zero we owe them. A sale adds its total and
  every payment takes its amount off. What is not paid is the debt.
- A payment may also cover an older debt, but it may not leave a customer with an advance. Someone who is both a
  customer and a supplier is not held to this, because either sign is normal for them.
- A money account never goes below zero.
- Going over the credit limit does not stop a sale. The answer says that the limit is passed.
- Cancelling adds a mirror row with the opposite sign for every row of the posting, dated on the day of the
  cancellation. The goods go back to the same lots at the same cost.
- A sale whose debt was paid off later is not cancelled before that payment is.
- A draft written at an old price is not posted at it.
- Document numbers have no gaps. A posting that fails gives its number back.
- Posting or cancelling the same document twice does it once. The second attempt waits for the first and is then
  told that the document has changed.

## Example

Tea sells at 2.10 a piece. Two lots are in stock:

```
lot A   received first   120 pieces at 1.5000   expires 1 March 2027
lot B   received later    60 pieces at 1.6000   expires 15 January 2027
```

A customer buys 70 pieces and pays 100.00 in cash. Lot B expires sooner, so it goes first and is emptied. The posting
writes five rows:

```
stock movements        S-000001   lot B      -60    -96.00
                       S-000001   lot A      -10    -15.00
counterparty entries   S-000001   customer         +147.00
                       S-000001   customer         -100.00
money entries          S-000001   cash             +100.00
```

The sale cost 111.00, the customer owes 47.00 and lot A holds 110 pieces worth 165.00. Cancelling the sale adds the
same five rows with the opposite signs, and both lots are as they were.

The rounding rule in small: three pieces bought for 1.00 in all have a unit cost of 0.3333. Sold one at a time they
cost 0.33, 0.33 and 0.34.

## Where to look

- `Domain/Lot.cs` has the cost rule: `CostOf` and `Apply`.
- `Posting/PostingRules.cs` has `Fefo`: the order of the lots, the check that there is enough, and the take itself.
- `Posting/LedgerBatch.cs` collects the rows of one posting. `LedgerWriter` writes them and moves the balances.
- `Posting/Sales.cs` posts and cancels a sale. `SalePoster` is the place where the rules above meet.
- `Posting/Reverser.cs` writes the mirror rows.
- `Posting/ITradeLedger.cs` names the locking steps and the order they are taken in. `Persistence/TradeLedger.cs`
  is their SQL: `SELECT ... FOR UPDATE` on the lots, an upsert for the numbers, `UPDATE ... RETURNING` for the
  balances.
- The end of the migration in `Persistence/Migrations` has the trigger that keeps the ledgers append-only.

The tests are the most exact description of the rules. Each test name is one rule.

```
dotnet test
```

It needs the .NET 10 SDK and Docker. The tests that post documents start PostgreSQL 18 in a container.
`PostingConcurrencyTests` runs two sales against the last units of a lot and posts one draft twice at the same
moment.

To try it by hand:

```
docker compose up -d
dotnet run --project src/StockLedger.Api
```

The host applies the migration and adds one product, a supplier, a customer and a cash account to an empty database.

```
GET  /catalog                      the ids of those rows
POST /goods-receipts               saves a draft, answers its id and version
POST /goods-receipts/{id}/post     { "version": "..." }
POST /sales                        saves a draft
POST /sales/{id}/post              { "version": "..." }
POST /sales/{id}/cancel            { "version": "...", "reason": "..." }
GET  /products/{id}/stock          the lots in the order a sale will take them
GET  /customers/{id}/balance       the balance and the rows it is the sum of
```

A sale draft looks like this. The date may not be in the future, and a line without `unitPrice` is sold at the
product's own price.

```json
{
  "documentDate": "yyyy-mm-dd",
  "customerId": "...",
  "lines": [{ "productId": "...", "quantity": 70 }],
  "payments": [{ "accountId": "...", "amount": 100 }]
}
```

Some words in the data are Azerbaijani. A qəpik is a hundredth of a manat. "ədəd" is a piece and "qutu" is a box.
`QB` in a receipt number is short for "qəbul" (receipt), and `S` for "satış" (sale).

## What is not here

The full system has users and permissions, several companies and branches, returns, write-offs, payments as
documents of their own, drafts that can be edited, and a nightly job that adds up every ledger again and compares
the sums with the stored balances. None of that is in this repository. A request is checked only by the domain
classes here; the full system checks its shape first.

Some limits are worth knowing:

- Every sale takes its number from one counter row and holds it until it commits, so sales are posted one after
  another. That is the price of numbers without gaps, and it suits a trader with a few sellers.
- Ids are made in the application from the time. Rows written by one posting get ids of the same millisecond, so
  their order among themselves is not the order they were written in.
- There is one currency and no tax.
- The business day is the calendar day in Baku.

There is no licence file. The code is published to be read.
