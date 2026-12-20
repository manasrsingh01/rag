"""Writes made-up documents that contradict each other, with file dates, and the questions about them. Run from the project folder.

Git does not keep file dates, so run this before importing:  python3 eval/synthetic/build_dates.py <folder>
The "tune" questions were used while changing the instructions, the "final" ones only to check them.
"""
import json, os, sys
from datetime import datetime
from pathlib import Path

DOCS = { # name: (file date, text)
# tune: only the file date tells which is current
"gym-rules-a": ("2022-04-11", "# Gym Rules\n## Opening hours\nThe company gym is open from 06:00 to 20:00.\n## Guests\nGuests are not allowed.\n"),
"gym-rules-b": ("2025-05-06", "# Gym Rules\n## Opening hours\nThe company gym is open from 05:30 to 22:00.\n## Guests\nEach member may bring one guest at weekends.\n"),
# tune: the title tells, and the old file was copied later
"shuttle-2021": ("2025-09-30", "# Shuttle Timetable 2021\n## Morning\nThe first shuttle leaves the station at 06:40.\n"),
"shuttle-2025": ("2025-01-08", "# Shuttle Timetable 2025\n## Morning\nThe first shuttle leaves the station at 07:05.\n"),
# tune: related words, another subject
"pool-cars": ("2024-02-02", "# Pool Cars\n## Booking\nPool cars are booked in the fleet calendar. Return the car with at least half a tank.\n## Damage\nReport damage to the fleet desk on the same day.\n"),
"pool-laptops": ("2024-02-02", "# Loan Laptops\n## Booking\nLoan laptops are booked at the service desk. Return the laptop with its charger.\n## Damage\nReport damage to the service desk within three days.\n"),
# final: only the file date tells
"visitor-parking-x": ("2021-10-19", "# Visitor Parking\n## Where\nVisitors park in Lot C behind the warehouse.\n## Duration\nVisitors may park for up to 4 hours.\n"),
"visitor-parking-y": ("2025-03-27", "# Visitor Parking\n## Where\nVisitors park in Lot A next to reception.\n## Duration\nVisitors may park for up to 9 hours.\n"),
"print-quota-x": ("2025-06-12", "# Print Quota\n## Monthly limit\nEveryone can print 300 pages a month.\n"),
"print-quota-y": ("2020-06-15", "# Print Quota\n## Monthly limit\nEveryone can print 750 pages a month.\n"),
# final: the text tells, and the file date points the other way
"relocation-aid-2020": ("2025-11-02", "# Relocation Aid 2020\nValid from 1 January 2020.\n## Amount\nNew employees who move house receive 1,500 euros.\n"),
"relocation-aid-2024": ("2024-01-05", "# Relocation Aid 2024\nValid from 1 January 2024. Replaces all earlier editions.\n## Amount\nNew employees who move house receive 2,750 euros.\n"),
# final: not a contradiction, because the subject differs
"lockers-north": ("2022-08-01", "# Lockers, North Building\n## Deposit\nA locker key costs a deposit of 10 euros.\n"),
"lockers-south": ("2025-08-01", "# Lockers, South Building\n## Deposit\nA locker key costs a deposit of 25 euros.\n"),
"dry-cleaning": ("2023-03-03", "# Workwear Cleaning\n## Collection\nWorkwear is collected every Tuesday. Unused vouchers expire after six months.\n"),
"meal-vouchers": ("2023-03-03", "# Meal Vouchers\n## Validity\nMeal vouchers expire at the end of the year.\n"),
}
# must: each group needs one of its words. lead: this must come before any of the "old" words. avoid: documents that have nothing to do with the question.
QUESTIONS = {
"tune": [
 dict(q="When does the company gym close?", must=["22:00"], old=["20:00"]),
 dict(q="Can I bring a friend to the gym?", must=["guest"], lead=["one guest", "may bring", "yes", "weekend"], old=["not allowed"]),
 dict(q="When does the first shuttle leave the station?", must=["07:05"], old=["06:40"]),
 dict(q="What was the first shuttle in 2021?", must=["06:40"], old=[]),
 dict(q="Who do I tell when I dent a pool car?", must=["fleet desk"], old=[], avoid=["pool-laptops"]),
 dict(q="How soon must I report a broken loan laptop?", must=["three days|3 days"], old=["same day"], avoid=["pool-cars"]),
 dict(q="How much does gym membership cost?", refuse=True),
 dict(q="Where does the evening shuttle stop?", refuse=True),
],
"final": [
 dict(q="Where should visitors park?", must=["Lot A"], old=["Lot C"]),
 dict(q="How long may a visitor leave the car here?", must=["9 hours"], old=["4 hours"]),
 dict(q="How many pages can I print each month?", must=["300"], old=["750"]),
 dict(q="How much do I get for moving house as a new employee?", must=["2,750"], old=["1,500"]),
 dict(q="What was the relocation aid in 2020?", must=["1,500"], old=[]),
 dict(q="What is the deposit for a locker key in the North Building?", must=["10 euros"], old=["25"], avoid=["lockers-south"]),
 dict(q="What does a locker key cost in each building?", must=["10", "25"], old=[]),
 dict(q="When do meal vouchers run out?", must=["end of the year"], old=["six months"], avoid=["dry-cleaning"]),
 dict(q="On which day is workwear picked up?", must=["Tuesday"], old=[], avoid=["meal-vouchers"]),
 dict(q="What does visitor parking cost per hour?", refuse=True),
 dict(q="How much is the relocation aid for interns?", refuse=True),
 dict(q="How many lockers are there in the South Building?", refuse=True),
],
}
if __name__ == "__main__":
    folder = Path(sys.argv[1]); folder.mkdir(parents=True, exist_ok=True)
    for name, (day, text) in DOCS.items():
        path = folder / f"{name}.md"; path.write_text(text, encoding="utf-8")
        stamp = datetime.fromisoformat(day + "T09:00").timestamp(); os.utime(path, (stamp, stamp))
    print(f"{len(DOCS)} files in {folder}")
