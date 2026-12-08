# Adding Backlog and In review to a board by hand

This guide adds the **Backlog** and **In review** columns to a GitHub project board on GitHub's own pages, then sets the board's two workflows and tells Designated Driver about the new columns.  It takes about ten minutes, once per board.

From v0.9.0 the app does part A itself: set-up adds the columns to a board it creates, and Scan, Check and the set-up wizard offer **Add Backlog and In review to board N** for a board already in use.  Use this guide when you would rather make the change yourself, or with an older version of the app.  Part B is by hand in every version; part C is needed only up to v0.9.0.

## Before you start

- You need admin access to the board.
- Know the board's address.  A user's board is `https://github.com/users/OWNER/projects/N`; an organisation's is `https://github.com/orgs/ORG/projects/N`.
- Look at the columns the board has now.  A board made by GitHub or by set-up has **Todo**, **In Progress** and **Done**.
- If the board has both **Ready** and **Todo**, add **In review** only.  On that board Todo is the backlog, so skip every step below that names Backlog.

## What not to do

These are the mistakes that switch off GitHub's built-in automations or lose cards' places.  None of the steps below asks for any of them.

- Don't delete Todo, In Progress or Done, and don't delete one to make it again.  A column made again is a new column to GitHub: the automations that pointed at the old one stop, and its cards lose their status.
- Don't rename Todo, In Progress or Done.
- Don't add the columns with a script or an API call of your own.
- Don't change any other field or setting on the pages you open.

## Part A: add the two columns

1. Open the board on GitHub.
2. At the top right of the board, click the **...** menu and choose **Settings**.
3. In the list of fields on the left, click **Status**.  The page shows the field's options, one per column, in the order the board shows them.
4. Check the list reads **Todo**, **In Progress**, **Done** (and, on an older board, perhaps Ready).  If Backlog or In review is already there, don't add it again.
5. Add an option and name it exactly `Backlog`.
6. Drag **Backlog** by the handle at its left to the top of the list.
7. Add another option and name it exactly `In review`: capital I, small r, one space.
8. Drag **In review** to sit directly below **In Progress**.
9. Optional: click the pencil beside each new option and set its colour and description.  The app uses Gray and "This item hasn't been read yet" for Backlog, and Blue and "This item has a pull request open" for In review.
10. If the page has a **Save** button, press it.
11. Reload the page and check the list reads, top to bottom:

    | Order | Option |
    |---|---|
    | 1 | Backlog |
    | 2 | Todo |
    | 3 | In Progress |
    | 4 | In review |
    | 5 | Done |

12. Go back to the board.  If the two new columns aren't showing, scroll to the right of the last column, click **+** and tick them.  A view only shows the columns ticked there.

## Part B: set the board's workflows

1. On the board, click the **...** menu at the top right and choose **Workflows**.
2. Check **Item closed** and **Pull request merged** are still on, each setting Status to Done.  They are on when the board is made; if either is off after part A, stop and put it right before going on.
3. Click **Item added to project**, then **Edit** at the top right.
4. Set it to act on issues only: untick pull requests.
5. Set **Status** to **Backlog**.
6. Click **Save and turn on workflow**.
7. Click **Auto-add to project**, then **Edit**.
8. Choose the repository the board belongs to.
9. Set the filter to exactly `is:issue is:open`.
10. Click **Save and turn on workflow**.

Auto-add takes issues opened or changed from now on.  It doesn't add the issues that are already open; the Status screen in Designated Driver offers to add those.

## Part C: tell Designated Driver

After v0.9.0 there is nothing to do here.  With the **New issues** and **In review** boxes in the repository's Settings empty, New issue uses the board's Backlog and Submit uses its In review, matched by name without regard to case.  Type a name in a box only for a column named differently.

Up to v0.9.0, Submit moves a card to In review only when the box names the column:

1. Open the repository's **Settings** in Designated Driver.
2. If **Read from GitHub** is shown, press it.  It fills the column boxes from the board.  It is shown only for a repository the app did not set up.
3. If it isn't shown, type `In review` in the **In review** box.  The **New issues** box can stay empty: the app uses Backlog when the board has one.
4. Check the **In review** box reads `In review`, then press **Save**.

Without this, Submit in those versions opens the pull request but doesn't move the issue's card to In review.

## Check the result

1. Run this, with the board's number and owner, and check it prints the five names in order:

   ```powershell
   gh project field-list N --owner OWNER --format json --jq '.fields[] | select(.name=="Status") | .options[].name'
   ```

2. In Designated Driver, open **Status** and press **Refresh**.  It should say nothing about a missing column, and **Adding to the board** should say the board's Auto-add workflow adds new issues.
3. Open a test issue on GitHub.  Within a minute its card should appear on the board in **Backlog**.
4. Close the test issue.  Its card should move to **Done**, which shows the built-in automations still work.

## If something went wrong

| What you see | What to do |
|---|---|
| A new column has a typing mistake | In the board's settings, click the pencil beside the option and correct the name.  Don't delete it and add it again once cards are in it. |
| A new column is in the wrong place | Drag it in the Status field's list of options.  Moving an option changes nothing else. |
| The column is in the settings but not on the board | Scroll right on the board, click **+** and tick it. |
| New issues land in Todo, or with no status | Part B, steps 3 to 6: Item added to project is off, or sets a different status. |
| Issues opened on GitHub don't reach the board | Part B, steps 7 to 10: Auto-add to project is off, names another repository, or has a different filter. |
| Submit says the board has no In review column | The name in the app's Settings and the name on the board differ.  Correct whichever is wrong; capitals don't matter, other characters do. |
| Closing an issue no longer moves its card to Done | Item closed is off on the Workflows page.  Open it and turn it on with Status: Done. |
