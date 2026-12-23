---
id: Gnu-fe1w
status: in_progress
deps: []
links: []
created: 2026-03-07T00:36:48Z
type: task
priority: 2
assignee: Matt Burke
---
# Scrape NYL Command 

Try to automate the login and hitting the json apis behind NYL to get access to
recent data.

I'd like to keep this lightweight and not do browser automation, just use
HttpClient and/or AngleSharp.

I should be able to run the nyl subcommand on the main executable. It will
prompt for username and password, then attempt to login via the login
form

## Auth

Login Screen: https://secureaccountview.com/BFWeb/clients/nylifunds/index

GET that page html and use AngleSharp to parse it and find the form elements.
Use the form html to submit the login form.

Username and password entered via terminal prompt

## Portfolio Data

Portfolio GET `https://secureaccountview.com/BFWeb/clients/nylifunds/portfolioJSON?csrf_token=052f1b57-61a5-4516-a1d6-e8488f8c4430&_=1772844004383`

Looks like there is a CSRF token to keep track of and submit to the API along
with cookies.

Print a table of transactions to the screen.



## Notes

**2026-03-07T00:56:40Z**

## Implementation Plan

### New packages
- AngleSharp — HTML parsing for login form extraction
- HttpClient — built-in to .NET

### New folder: Nyl/

**Nyl/NylScraper.cs** — Core HTTP orchestration:
1. GET login page HTML
2. Parse with AngleSharp to find form action and all hidden input fields
3. POST login form with credentials + hidden fields, auto-following redirects, preserving cookies
4. Extract CSRF token from post-login page/cookies
5. GET portfolio JSON endpoint with cookie jar + CSRF token
6. Deserialize and return typed list

**Nyl/PortfolioData.cs** — Record types matching portfolio JSON (System.Text.Json)

**Nyl/NylCommand.cs** — MediatR request/handler; request carries Username and Password as properties, handler calls NylScraper and returns list of objects

### Changes to Program.cs
- Add branch for args[0] == 'nyl' calling RunNyl()
- RunNyl() prompts for username/password (masked), dispatches NylCommand via MediatR, prints result table to console

### Key details
- HttpClientHandler with UseCookies=true and AllowAutoRedirect=true
- Service layer has no console I/O — only Program.cs prompts and prints
- Returns typed portfolio objects, not raw strings
