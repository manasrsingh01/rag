"""Writes the made-up evaluation documents and eval/synthetic/questions.json. Run from the project folder."""
import json
from pathlib import Path

HERE = Path(__file__).parent
DOCS = {
"expense-policy-2023": """# Travel and Expense Policy 2023
Effective 1 March 2023. Owner: Finance.
## Meals
Staff travelling overnight may claim up to 45 euros per day for meals. Receipts are needed for any single item above 15 euros.
## Hotels
Hotel rooms are reimbursed up to 140 euros per night. Bookings must go through the travel desk.
## Submitting claims
Claims must be submitted within 60 days of the trip. Late claims need a director's signature.
""",
"expense-policy-2025": """# Travel and Expense Policy 2025
Effective 1 February 2025. This edition replaces the 2023 policy. Owner: Finance.
## Meals
Staff travelling overnight may claim up to 58 euros per day for meals. Receipts are needed for any single item above 20 euros.
## Hotels
Hotel rooms are reimbursed up to 165 euros per night, or 210 euros in capital cities.
## Submitting claims
Claims must be submitted within 30 days of the trip. Claims received later than that are rejected.
## Rail and air
Rail is the default for journeys under five hours. Economy class applies to all flights shorter than seven hours.
""",
"remote-work": """# Working From Home Guideline
## Who can do it
Employees who have finished their probation may work from home up to three days a week. Workshop and assembly roles are excluded.
## Equipment
The company lends a monitor and a chair. Employees receive a one-time allowance of 250 euros for a desk.
## Core hours
Everyone must be reachable between 10:00 and 15:00 local time.
## Working abroad
Working from another country is allowed for at most 20 days a year and needs approval from payroll, because of tax rules.
""",
"parental-leave": """# Parental Leave
## Birth parent
The birth parent receives 26 weeks at full pay, followed by up to 13 weeks at half pay.
## Second parent
The second parent receives 8 weeks at full pay, which can be split into two blocks within the first year.
## Notice
Please tell your manager at least 10 weeks before the planned start.
## Adoption
Adopting parents have the same entitlement as the birth parent.
""",
"security-handbook": """# Information Security Handbook
## Passwords
Passwords must have at least 14 characters. They do not expire, but must be changed after a suspected breach.
## Lost devices
Report a missing laptop or phone to the service desk within one hour. The device is then wiped remotely.
## Data classes
Data is Public, Internal, or Restricted. Restricted files must never be sent by email; use the Vault share instead.
## Visitors
Guests must wear a red badge and be accompanied at all times.
""",
"incident-vault-outage": """# Post-incident Review: Vault Share Outage
Date of incident: 14 May 2025. Severity: 2.
## What happened
The Vault file share was unavailable for 3 hours and 20 minutes. About 340 people could not open Restricted files.
## Cause
An expired TLS certificate on the storage gateway. The renewal job had been failing silently since April because its service account was disabled.
## Follow-up
Alerts now fire 21 days before any certificate expires. Priya Nandakumar owns this action.
""",
"incident-paint-line": """# Post-incident Review: Paint Line Stoppage
Date of incident: 2 September 2025. Severity: 1.
## What happened
The paint line in Esbjerg stood still for 11 hours. Forty-two frames had to be stripped and painted again.
## Cause
A pressure regulator froze after the air dryer failed. The dryer's filter had not been replaced at the scheduled service.
## Follow-up
A spare regulator is now kept on site. Tomas Lindqvist owns this action. The estimated loss was 86,000 euros.
""",
"kestrel-gripper-datasheet": """# Kestrel Gripper Datasheet
## Overview
The Kestrel is an electric two-finger gripper for light assembly.
## Specifications
| Model | Max payload | Grip force | Stroke | Weight |
| --- | --- | --- | --- | --- |
| KG-20 | 2.0 kg | 60 N | 50 mm | 0.8 kg |
| KG-50 | 5.0 kg | 140 N | 85 mm | 1.3 kg |
| KG-90 | 9.0 kg | 235 N | 110 mm | 2.1 kg |
## Environment
Rated IP54. Operating temperature is 5 to 45 degrees Celsius.
""",
"osprey-camera-datasheet": """# Osprey Camera Datasheet
## Overview
The Osprey is an industrial camera for inspection on moving lines.
## Specifications
| Model | Resolution | Frame rate | Interface | Power draw |
| --- | --- | --- | --- | --- |
| OC-5 | 5 megapixels | 75 fps | GigE | 4.2 W |
| OC-12 | 12 megapixels | 30 fps | GigE | 5.1 W |
| OC-12X | 12 megapixels | 140 fps | CoaXPress | 9.6 W |
## Environment
Rated IP67 with the optional lens tube. Operating temperature is 0 to 50 degrees Celsius.
""",
"tern-controller-manual": """# Tern Controller Manual
## Status lights
A steady green light means the controller is running. Slow amber blinking means it is waiting for a program. Fast red blinking means the emergency stop is active.
## Error codes
| Code | Meaning | Remedy |
| --- | --- | --- |
| E-104 | Encoder signal lost | Check connector X7 |
| E-131 | Drive over temperature | Clean the fan and wait ten minutes |
| E-207 | Memory battery low | Replace the CR2450 cell within 30 days |
| E-310 | Safety relay fault | Do not restart. Call service. |
## Factory reset
Hold the blue button for 12 seconds while switching the power on. Stored programs are erased.
""",
"tern-release-notes": """# Tern Controller Firmware Release Notes
## Version 4.2
Released 18 August 2025. Adds support for the OC-12X camera. Fixes a fault where E-131 was reported after a cold start.
## Version 4.1
Released 3 March 2025. Programs can now be backed up over the network. The web interface requires a login by default.
## Version 4.0
Released 11 November 2024. First release with the new motion planner. Programs made with 3.x must be converted with the Migrate tool.
""",
"supplier-contract-brightmetal": """# Supply Agreement: Brightmetal GmbH
Signed 9 January 2025. Contract number SA-2291.
## Term
The agreement runs for 36 months and renews for 12 months at a time unless one side gives 90 days' notice.
## Delivery
Standard lead time is 15 working days. For each full week of delay, Brightmetal credits 2 percent of the order value, up to 10 percent.
## Payment
Invoices are due 45 days after receipt.
""",
"supplier-contract-nordkabel": """# Supply Agreement: Nordkabel AS
Signed 22 April 2025. Contract number SA-2340.
## Term
The agreement runs for 24 months. It ends automatically and must be renegotiated to continue.
## Delivery
Standard lead time is 8 working days. Express delivery within 48 hours costs an extra 12 percent.
## Payment
Invoices are due 30 days after receipt. Paying within 10 days earns a 1.5 percent discount.
""",
"meeting-product-council-june": """# Product Council Minutes, 12 June 2025
Present: Ingrid Solheim (chair), Mateus Prado, Priya Nandakumar, Tomas Lindqvist.
## Decisions
The KG-90 gripper launch moves from September to November 2025, because the motor supplier cannot deliver samples in time.
The OC-5 camera stays in the catalogue for two more years.
## Actions
Mateus Prado will present a pricing proposal for the KG-90 at the next meeting.
""",
"meeting-product-council-july": """# Product Council Minutes, 10 July 2025
Present: Ingrid Solheim (chair), Mateus Prado, Tomas Lindqvist. Apologies: Priya Nandakumar.
## Decisions
The KG-90 list price is set at 2,480 euros. Distributors receive 22 percent off.
The council rejected the proposal to rename the Osprey range.
## Actions
Ingrid Solheim will tell distributors about the new launch month before the end of July.
""",
"onboarding": """# Your First Weeks
## Before day one
You get your laptop by courier three working days before you start.
## First day
Meet your buddy at reception at 09:30. Your buddy is not your manager and will not assess you.
## First month
Complete the safety course and the security course. Both are in the Learning Hub. Probation lasts six months.
""",
"safety-forklift": """# Forklift Safety Rules
## Licence
Only people with a valid licence may drive. Licences must be renewed every five years.
## Speed
The limit is 8 km/h indoors and 12 km/h in the yard.
## Batteries
Charge batteries only in the ventilated bay. Wear goggles and gloves when topping up the fluid.
## Reporting
Near misses must be logged on the same shift, even when nobody was hurt.
""",
"sustainability-report": """# Sustainability Report 2024
## Energy
Electricity use fell by 9 percent compared with 2023, to 12.4 gigawatt hours. Rooftop solar supplied 17 percent of it.
## Waste
Of all production waste, 81 percent was recycled. The target for 2026 is 90 percent.
## Transport
Moving freight from road to rail saved 410 tonnes of carbon dioxide.
""",
"warranty-terms": """# Warranty Terms
## Period
Grippers and cameras are covered for 24 months from delivery. Controllers are covered for 36 months.
## Exclusions
Wear parts such as finger pads, belts, and seals are not covered. Opening the housing ends the warranty.
## Claims
Send the serial number and a photo of the fault. We ship a replacement within five working days if the claim is accepted.
""",
"warranty-faq-old": """# Warranty Questions and Answers (2022)
## How long is the cover?
All products, including controllers, are covered for 12 months from delivery.
## Who pays for shipping?
The customer pays to send the item to us. We pay for the return.
""",
"canteen": """# Canteen Information
## Opening hours
Breakfast is served from 07:15 to 09:00 and lunch from 11:30 to 13:45. The canteen is closed at weekends.
## Prices
A hot lunch costs 5.40 euros for staff and 9.80 euros for guests.
## Allergies
Tell the kitchen about allergies one day ahead and a separate plate will be prepared.
""",
"training-budget": """# Learning and Development
## Budget
Each employee may spend 1,200 euros a year on courses, books, and conferences. Unused money does not carry over.
## Study leave
Up to five paid days a year can be used for exams.
## Repayment
Anyone who resigns within 12 months of a course that cost more than 2,000 euros repays half of it.
""",
"site-move-galway": """# Galway Site Move
## Plan
The Galway team moves from Harbour Road to the Parkmore estate on 6 October 2025.
## Parking
The new building has 64 parking spaces, of which 12 have chargers. Bicycles go in the locked cage behind the loading dock.
## Contacts
Aoife Brennan coordinates the move. Questions about desks go to the facilities mailbox.
""",
"customer-survey": """# Customer Survey 2025
## Results
We received 412 responses. Overall satisfaction rose from 7.6 to 8.1 out of 10.
## What customers like
Customers praised the quick answers from technical support, which replies in 4 hours on average.
## What to improve
The most frequent complaint was unclear documentation. Delivery delays came second.
""",
}

F, T, M, U, C, N = "factual", "table", "multiDocument", "followUp", "conflicting", "unanswerable"
Q = []
def q(kind, question, expected="", facts=(), evidence=(), history=()):
    for file, quote in evidence:
        assert " ".join(quote.split()) in " ".join(DOCS[file].split()), (file, quote)
    Q.append({"id": f"{kind[:3]}{sum(x['type'] == kind for x in Q) + 1:02}", "type": kind, "question": question,
              "history": [{"question": a, "answer": b} for a, b in history], "expected": expected, "mustContain": list(facts),
              "evidence": [{"file": f + ".md", "quote": t} for f, t in evidence], "approved": True})

# Factual, worded differently from the documents
q(F, "My work computer was stolen on the train. How quickly do I have to let IT know?", "Within one hour, to the service desk.", ["one hour|1 hour|an hour"], [("security-handbook", "within one hour")])
q(F, "Can I use email to send a colleague a highly confidential file?", "No. Restricted files must never be emailed; use the Vault share.", ["vault"], [("security-handbook", "Restricted files must never be sent by email")])
q(F, "What is the minimum length for my login credentials?", "14 characters.", ["14"], [("security-handbook", "at least 14 characters")])
q(F, "Does the company chip in for home office furniture?", "Yes: it lends a monitor and chair and gives a one-time 250 euro desk allowance.", ["250"], [("remote-work", "one-time allowance of 250 euros")])
q(F, "I'd like to spend a month working from my parents' place in Spain. What is the yearly maximum?", "20 days a year, with payroll approval.", ["20"], [("remote-work", "at most 20 days a year")])
q(F, "How much paid time off does a father get when his partner has a baby?", "8 weeks at full pay.", ["8 weeks|eight weeks"], [("parental-leave", "8 weeks at full pay")])
q(F, "Why could nobody get at the confidential share in May 2025?", "An expired TLS certificate on the storage gateway.", ["certificate"], [("incident-vault-outage", "expired TLS certificate")])
q(F, "How much money did we lose when painting stopped in Esbjerg?", "About 86,000 euros.", ["86000"], [("incident-paint-line", "86,000 euros")])
q(F, "What happens if Brightmetal ships late?", "It credits 2 percent of the order value per full week of delay, up to 10 percent.", ["2 percent|2%", "10 percent|10%"], [("supplier-contract-brightmetal", "credits 2 percent of the order value")])
q(F, "How do I wipe a Tern controller back to its original state?", "Hold the blue button for 12 seconds while switching the power on.", ["blue", "12 seconds"], [("tern-controller-manual", "Hold the blue button for 12 seconds")])
q(F, "The lamp on the controller is flashing red rapidly. What does that tell me?", "The emergency stop is active.", ["emergency stop"], [("tern-controller-manual", "Fast red blinking means the emergency stop is active")])
q(F, "How fast can I drive a lift truck inside the building?", "8 km/h.", ["8 km/h"], [("safety-forklift", "8 km/h indoors")])
q(F, "What share of our power came from panels on the roof in 2024?", "17 percent.", ["17 percent|17%"], [("sustainability-report", "Rooftop solar supplied 17 percent")])
q(F, "Until what time can I get a midday meal on site?", "13:45.", ["13:45"], [("canteen", "lunch from 11:30 to 13:45")])
q(F, "If I quit shortly after an expensive course, do I owe anything?", "Half the cost, if you resign within 12 months of a course over 2,000 euros.", ["half|50 percent|50%"], [("training-budget", "repays half of it")])
q(F, "Who is organising the relocation of the Galway office?", "Aoife Brennan.", ["aoife brennan"], [("site-move-galway", "Aoife Brennan coordinates the move")])
q(F, "What do customers complain about most?", "Unclear documentation.", ["documentation"], [("customer-survey", "most frequent complaint was unclear documentation")])
q(F, "Will my warranty still count if I unscrew the case?", "No, opening the housing ends the warranty.", [], [("warranty-terms", "Opening the housing ends the warranty")])

# Tables
q(T, "Which Kestrel model can lift 5 kilograms?", "KG-50.", ["kg-50"], [("kestrel-gripper-datasheet", "KG-50 | 5.0 kg")])
q(T, "How hard does the largest Kestrel gripper squeeze?", "235 N.", ["235"], [("kestrel-gripper-datasheet", "9.0 kg | 235 N")])
q(T, "What is the opening travel of the KG-20?", "50 mm.", ["50 mm"], [("kestrel-gripper-datasheet", "60 N | 50 mm")])
q(T, "How many pictures per second does the OC-12X take?", "140 fps.", ["140"], [("osprey-camera-datasheet", "12 megapixels | 140 fps")])
q(T, "Which Osprey camera doesn't use GigE?", "The OC-12X, which uses CoaXPress.", ["oc-12x"], [("osprey-camera-datasheet", "140 fps | CoaXPress")])
q(T, "How many watts does the OC-5 need?", "4.2 W.", ["4.2"], [("osprey-camera-datasheet", "GigE | 4.2 W")])
q(T, "The Tern shows E-207. What should I do?", "Replace the CR2450 cell within 30 days.", ["cr2450"], [("tern-controller-manual", "Replace the CR2450 cell within 30 days")])
q(T, "Which connector do I check when the encoder signal disappears?", "X7.", ["x7"], [("tern-controller-manual", "Encoder signal lost | Check connector X7")])
q(T, "Which Tern error means I must not switch it back on?", "E-310, safety relay fault.", ["e-310"], [("tern-controller-manual", "E-310 | Safety relay fault | Do not restart")])

# Needs two documents
q(M, "Which supplier gives us longer to pay, Brightmetal or Nordkabel?", "Brightmetal: 45 days against 30.", [], [("supplier-contract-brightmetal", "due 45 days after receipt"), ("supplier-contract-nordkabel", "due 30 days after receipt")])
q(M, "Compare the normal delivery times of Brightmetal and Nordkabel.", "15 working days and 8 working days.", ["15", "8"], [("supplier-contract-brightmetal", "lead time is 15 working days"), ("supplier-contract-nordkabel", "lead time is 8 working days")])
q(M, "What will the KG-90 cost and when does it go on sale?", "2,480 euros, in November 2025.", ["2480", "november"], [("meeting-product-council-july", "list price is set at 2,480 euros"), ("meeting-product-council-june", "from September to November 2025")])
q(M, "Which works in colder conditions, the Kestrel or the Osprey?", "The Osprey: 0 degrees against 5.", [], [("kestrel-gripper-datasheet", "5 to 45 degrees"), ("osprey-camera-datasheet", "0 to 50 degrees")])
q(M, "Which firmware does the Tern controller need for the 140 fps camera?", "Version 4.2.", ["4.2"], [("tern-release-notes", "Adds support for the OC-12X camera"), ("osprey-camera-datasheet", "12 megapixels | 140 fps")])
q(M, "How many months after joining can I start working from home?", "After six months, when probation ends.", ["six months|6 months"], [("onboarding", "Probation lasts six months"), ("remote-work", "finished their probation")])
q(M, "Which incident stopped things for longer, the Vault outage or the paint line?", "The paint line: 11 hours against 3 hours 20 minutes.", [], [("incident-vault-outage", "3 hours and 20 minutes"), ("incident-paint-line", "stood still for 11 hours")])
q(M, "Who owns the follow-up actions from the 2025 Vault and paint line incidents?", "Priya Nandakumar and Tomas Lindqvist.", ["priya nandakumar", "tomas lindqvist"], [("incident-vault-outage", "Priya Nandakumar owns this action"), ("incident-paint-line", "Tomas Lindqvist owns this action")])

# Follow-ups
q(U, "And for guests?", "9.80 euros.", ["9.80"], [("canteen", "9.80 euros for guests")], [("What does a hot lunch cost for staff?", "A hot lunch costs 5.40 euros for staff [S1].")])
q(U, "What about outside?", "12 km/h in the yard.", ["12 km/h"], [("safety-forklift", "12 km/h in the yard")], [("What is the forklift speed limit indoors?", "It is 8 km/h indoors [S1].")])
q(U, "How much notice do I have to give for it?", "At least 10 weeks.", ["10 weeks|ten weeks"], [("parental-leave", "at least 10 weeks before")], [("How long is parental leave for the birth parent?", "26 weeks at full pay, then up to 13 weeks at half pay [S1].")])
q(U, "Is there a discount if we settle early?", "1.5 percent when paid within 10 days.", ["1.5"], [("supplier-contract-nordkabel", "1.5 percent discount")], [("When are Nordkabel invoices due?", "30 days after receipt [S1].")])
q(U, "How much does it weigh?", "1.3 kg.", ["1.3"], [("kestrel-gripper-datasheet", "85 mm | 1.3 kg")], [("What is the grip force of the KG-50?", "140 N [S1].")])
q(U, "When did that version come out?", "3 March 2025.", ["3 march 2025|march 3, 2025"], [("tern-release-notes", "Released 3 March 2025")], [("Which Tern firmware added network backups?", "Version 4.1 [S1].")])
q(U, "Do they cover us for longer than that?", "Yes, controllers are covered for 36 months.", ["36"], [("warranty-terms", "Controllers are covered for 36 months")], [("How long is the current warranty on cameras?", "24 months from delivery [S1]."), ("And what about Tern controllers?", "I can check that for you.")])

# Documents that disagree
q(C, "What is the daily meal allowance when travelling?", "58 euros since February 2025; it was 45 euros under the 2023 policy.", ["58"], [("expense-policy-2025", "up to 58 euros per day"), ("expense-policy-2023", "up to 45 euros per day")])
q(C, "How long do I have to hand in my travel costs?", "30 days under the 2025 policy; it was 60 days in 2023.", ["30"], [("expense-policy-2025", "within 30 days of the trip"), ("expense-policy-2023", "within 60 days of the trip")])
q(C, "What is the most I can spend on a hotel night?", "165 euros, or 210 in capital cities (2025 policy); it was 140 in 2023.", ["165", "210"], [("expense-policy-2025", "up to 165 euros per night"), ("expense-policy-2023", "up to 140 euros per night")])
q(C, "How long is the warranty on a controller?", "36 months under the current terms; a 2022 document says 12 months.", ["36"], [("warranty-terms", "Controllers are covered for 36 months"), ("warranty-faq-old", "covered for 12 months")])
q(C, "In which month does the KG-90 launch?", "November 2025, moved from September.", ["november"], [("meeting-product-council-june", "from September to November 2025")])
q(C, "From what amount do I need a receipt for a meal?", "Above 20 euros (2025 policy); it was 15 euros in 2023.", ["20"], [("expense-policy-2025", "single item above 20 euros"), ("expense-policy-2023", "single item above 15 euros")])

# Not in the documents, but close to something that is
for question in ["How many people work at the Esbjerg paint line?", "What is the grip force of the KG-120?", "Does the Osprey camera work with version 3.9 of the Tern firmware?",
                 "What is the dress code at the office?", "How many sick days do employees get per year?", "What discount does Brightmetal give for early payment?",
                 "Who is the chief executive?", "What does a vegetarian breakfast cost in the canteen?", "How loud is the Kestrel gripper in decibels?",
                 "What was the customer satisfaction score in 2021?", "Can I bring my dog to work?", "What is the Wi-Fi password for visitors?"]:
    q(N, question)

# Held back: written before any prompt change, and used only to confirm that a change helps in general
main, Q = Q, []
q(F, "How soon after a malfunction claim is approved do I get a new unit?", "Within five working days.", ["five|5"], [("warranty-terms", "within five working days")])
q(F, "Which day do I need to warn the cooks about my nut allergy?", "One day ahead.", ["one day|1 day|day before"], [("canteen", "one day ahead")])
q(F, "What protective gear do I need when refilling a truck battery?", "Goggles and gloves.", ["goggles", "gloves"], [("safety-forklift", "Wear goggles and gloves")])
q(F, "How long does support usually take to answer?", "4 hours on average.", ["4 hours|four hours"], [("customer-survey", "replies in 4 hours on average")])
q(F, "How many electric car charging points are there at Parkmore?", "12.", ["12"], [("site-move-galway", "12 have chargers")])
q(F, "Can I fly business class to a meeting four hours away?", "No. Economy applies to flights under seven hours.", [], [("expense-policy-2025", "Economy class applies to all flights shorter than seven hours")])
q(F, "Is leftover study money added to next year's?", "No, unused money does not carry over.", [], [("training-budget", "Unused money does not carry over")])
q(T, "What is the heaviest gripper in the Kestrel range?", "The KG-90, at 2.1 kg.", ["kg-90"], [("kestrel-gripper-datasheet", "110 mm | 2.1 kg")])
q(T, "The drive is too hot and the Tern shows a code. Which one, and how long do I wait?", "E-131; wait ten minutes.", ["e-131", "ten minutes|10 minutes"], [("tern-controller-manual", "Clean the fan and wait ten minutes")])
q(M, "Which of our two supply agreements carries on by itself if nobody does anything?", "Brightmetal's. Nordkabel's ends automatically.", [], [("supplier-contract-brightmetal", "renews for 12 months at a time"), ("supplier-contract-nordkabel", "It ends automatically")])
q(M, "Which is better protected against water, the gripper or the camera?", "The Osprey camera: IP67 against IP54.", [], [("kestrel-gripper-datasheet", "Rated IP54"), ("osprey-camera-datasheet", "Rated IP67")])
q(M, "What discount do distributors get on the KG-90, and how much can it lift?", "22 percent, and 9 kg.", ["22", "9|9.0"], [("meeting-product-council-july", "Distributors receive 22 percent off"), ("kestrel-gripper-datasheet", "KG-90 | 9.0 kg")])
q(U, "And for controllers?", "36 months.", ["36"], [("warranty-terms", "Controllers are covered for 36 months")], [("How long is the warranty on grippers under the current terms?", "24 months from delivery [S1].")])
q(U, "What did it cost us?", "About 86,000 euros.", ["86000"], [("incident-paint-line", "86,000 euros")], [("How long did the paint line in Esbjerg stand still?", "It stood still for 11 hours [S1].")])
for question in ["How much does a spare battery for the forklift cost?", "Who is the contact person at Brightmetal?", "What is the waterproof rating of the Tern controller?",
                 "How many weeks of leave does a grandparent get?", "What was our electricity use in 2022?", "Which hotel does the travel desk recommend in Berlin?"]:
    q(N, question)
held, Q = Q, main
(HERE / "questions-held-back.json").write_text(json.dumps({"collection": "eval", "questions": held}, indent=2, ensure_ascii=False) + "\n", "utf-8")

(HERE / "docs").mkdir(exist_ok=True)
for name, body in DOCS.items():
    (HERE / "docs" / f"{name}.md").write_text(body, "utf-8")
(HERE / "questions.json").write_text(json.dumps({"collection": "eval", "questions": Q}, indent=2, ensure_ascii=False) + "\n", "utf-8")
print(len(DOCS), "documents,", len(Q), "questions:", {k: sum(x["type"] == k for x in Q) for k in (F, T, M, U, C, N)})
