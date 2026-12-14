# Test Scenario Docs — Calendar Book Feature V01

| | |
| --- | --- |
| Feature | Calendar seat booking and its effect on the patient Appointments module |
| Route | `/calendar` |
| Related routes | `/appointments`, `/appointments/edit`, `/set-appointment`, `/` |
| Version | V01 |
| Source | `Components/Pages/Calendar.razor`, `Data/ScheduleService.cs`, `Data/ScheduleSeat.cs`, `Data/HealthRecordService.cs` |

A scenario passes only when every validation statement under it is true. Record the scenario id, the build, the accounts used, Pass or Fail, and the first validation that failed.

## 1. Scope

These scenarios cover:

- Who can open Calendar, and how a patient and a doctor reach it.
- The weekday seat map, week limits, and seat colors.
- Every patient action and every doctor action.
- Notices, texts, live refresh, and the 48-hour hold.
- The appointment row written when both sides confirm.
- Later changes on Appointments, the dashboard, and Set Appointment, and how each one changes the seat.

A hold is a reserved seat. The patient's Appointments list changes only when a seat locks, when a booked visit is cancelled, or when the patient later edits or deletes that visit.

## 2. Accounts and data

Prepare these accounts before the first scenario. Use a future weekday inside the next four weeks unless a scenario names a different time.

| Id | Role | Needs |
| --- | --- | --- |
| P1 | Patient | Phone on the profile, SMS consent granted, appointment reminders on, home address filled, profile photo saved. No appointments with D1. |
| P2 | Patient | No phone. No SMS consent. No photo. No connection to D1. |
| P3 | Patient | Active chart grant for D1. Used only where a second patient must see the same map. |
| D1 | Doctor | Display name, specialty, and clinic address filled. Profile phone with SMS consent. |
| D2 | Doctor | A second doctor, so search and "wrong calendar" cases have someone else. |
| Other | Signed-in account that is neither Patient nor Doctor | Only for the role check. |

Connection used by doctor offers: D1's name is on P1's doctor list, or P1 already has an appointment or a medication that names D1. P2 stays unconnected until a scenario says otherwise.

Seat words used below:

| Word on the map | Meaning |
| --- | --- |
| Open | Nobody holds it and no visit covers it |
| Held | One side confirmed. The other has not |
| Booked | Both confirmed, or a visit already covers that half hour |
| Closed | The doctor removed it from selection |
| Past | Start time is now or earlier. The button cannot be pressed |

## 3. Access and navigation

### CB-ACC-01 Signed-out user cannot open Calendar

- **Role:** Signed out
- **Steps:** Open `/calendar`.
- **Expected behavior:** The app asks the person to sign in. The seat map is not shown.
- **Validation:**
  - V1. The browser leaves `/calendar` for the sign-in page.
  - V2. No doctor names, seats, or notices are visible before sign-in.

### CB-ACC-02 A patient sees the patient calendar

- **Role:** P1
- **Steps:** Sign in. Open Calendar from the side nav.
- **Expected behavior:** The patient map loads, with doctor search and a live indicator.
- **Validation:**
  - V1. The address is `/calendar`.
  - V2. The heading is Calendar.
  - V3. The introduction says to pick a doctor and hold an open seat, that the seat locks when both confirm, that the visit shows up on Appointments, and that either person can cancel a pending request or a booked visit.
  - V4. A Live indicator is visible.
  - V5. A doctor search box with placeholder "Find a doctor" is visible.
  - V6. No patient dropdown is shown.

### CB-ACC-03 A doctor sees the doctor calendar

- **Role:** D1
- **Steps:** Sign in. Open Calendar from the doctor nav.
- **Expected behavior:** The doctor's own week loads, with a patient chooser.
- **Validation:**
  - V1. The introduction says to offer an open seat or confirm a seat a patient held, that both confirming adds the visit to the patient's appointment list, and that either person can cancel.
  - V2. A Patient dropdown is visible and includes "Choose a patient".
  - V3. The clinic line shows D1's name, specialty, and clinic address.
  - V4. The doctor nav shows Calendar and Set Appointment.
  - V5. The doctor nav does not show the patient Appointments item.

### CB-ACC-04 Any other role is turned away

- **Role:** Other
- **Steps:** Open `/calendar`.
- **Expected behavior:** The page explains that Calendar is only for patient and doctor accounts.
- **Validation:**
  - V1. The message is "The calendar is for patient and doctor accounts."
  - V2. No seat can be selected and no hold can be saved.

### CB-ACC-05 Patient entry points land on the same map

- **Role:** P1
- **Steps:** Open Calendar from the side nav. Go back. Open Appointments and choose Book a seat. Go back to the pictorial home and choose Calendar.
- **Expected behavior:** Each path opens the same patient calendar.
- **Validation:**
  - V1. Appointments shows a Book a seat control that goes to `calendar`.
  - V2. All three paths show the doctor search and the seat map.
  - V3. The first doctor in the list is selected without an extra click, and the address contains `doctor`.

### CB-ACC-06 Doctor cannot open another doctor's map

- **Role:** D1
- **Steps:** While signed in as D1, open `/calendar?doctor=` plus D2's user id.
- **Expected behavior:** The board stays D1's calendar.
- **Validation:**
  - V1. The clinic line names D1, not D2.
  - V2. D1 cannot hold, close, or confirm a seat on D2's calendar.

### CB-ACC-07 Patient Appointments page stays the patient's own list

- **Role:** D1, then P1
- **Steps:** As D1, open `/appointments`. As P1, open `/appointments`.
- **Expected behavior:** The appointment list is a patient page. A doctor does not manage that list from this route.
- **Validation:**
  - V1. P1 sees the Appointments heading, Add appointment, and Book a seat.
  - V2. D1 does not receive P1's appointment rows by opening `/appointments`.

## 4. Seat map

### CB-MAP-01 The week shows weekdays and half-hour seats

- **Role:** P1, with D1 selected
- **Steps:** Open the current bookable week. Count the days and the seats on one day.
- **Expected behavior:** Monday through Friday only. Seats start every 30 minutes from 8:00 AM through 4:30 PM.
- **Validation:**
  - V1. Five day columns appear. Saturday and Sunday do not.
  - V2. One day has 18 seats: 8:00, 8:30, 9:00, and so on through 4:30.
  - V3. Each open seat ends 30 minutes after it starts.
  - V4. The legend shows Open, Held, Booked, and Closed.
  - V5. The patient legend copy says a held seat is reserved until the other person answers or 48 hours pass, and that other patients only see that a seat is taken.

### CB-MAP-02 Today is focused, and the next week opens when this week is over

- **Role:** P1
- **Steps:** Open `/calendar` with no `week` value on a weekday before Friday 4:30. Repeat after Friday 4:30 has passed.
- **Expected behavior:** The board starts on a week that still has a future seat.
- **Validation:**
  - V1. Before Friday 4:30, the visible week contains today, and today's chip is selected.
  - V2. After Friday 4:30, the board moves to the next Monday–Friday week.
  - V3. The address `week` value is the Monday of the shown week, formatted `yyyy-MM-dd`.

### CB-MAP-03 Week buttons stop at the window edges

- **Role:** P1
- **Steps:** Choose Previous week until it disables. Return to the current week. Choose Next week until it disables.
- **Expected behavior:** The patient can look eight weeks back and sixteen weeks ahead, and no further.
- **Validation:**
  - V1. Previous week disables when the shown Monday is no later than 56 days before today.
  - V2. Next week disables when the shown Monday is 112 days after today or later.
  - V3. Changing weeks clears any selected seat.
  - V4. The selected doctor stays selected.

### CB-MAP-04 A past open seat cannot be selected

- **Role:** P1
- **Steps:** Open a week that contains an earlier time today, or a previous weekday. Try to press a seat whose start is now or earlier.
- **Expected behavior:** The seat reads Past and does not open a booking panel.
- **Validation:**
  - V1. The button is disabled.
  - V2. The label is Past.
  - V3. No reason box and no Hold this seat button appear for that time.

### CB-MAP-05 Doctor search filters the list

- **Role:** P1
- **Preconditions:** D1 and D2 both exist. D1 has a specialty and a clinic address.
- **Steps:** Type part of D1's name. Clear it. Type D1's specialty. Clear it. Type part of the clinic. Type a string that matches nobody.
- **Expected behavior:** The list narrows as the person types, without a search button.
- **Validation:**
  - V1. Name, specialty, and clinic matches are case-insensitive and keep D1 visible.
  - V2. A doctor who matches none of the three is hidden.
  - V3. No match shows "No doctor matches that search."
  - V4. Clearing the box restores the full list.

### CB-MAP-06 Connected doctors are listed first

- **Role:** P1
- **Preconditions:** P1 has an active chart grant for D1 and no grant for D2.
- **Steps:** Open Calendar and read the doctor cards from left to right.
- **Expected behavior:** Granted doctors lead the list and are marked.
- **Validation:**
  - V1. D1 appears before D2.
  - V2. D1's card shows "Your doctor".
  - V3. D2's card does not show that tag.
  - V4. P1 can still select D2 and hold an open seat. A grant is not required to hold.

### CB-MAP-07 No doctors

- **Role:** A patient account, in an environment where no doctor accounts exist
- **Steps:** Open Calendar.
- **Expected behavior:** The page says no doctor accounts are available.
- **Validation:**
  - V1. The message is "No doctor accounts are available yet."
  - V2. No seat map is shown.

### CB-MAP-08 Doctor with no connected patients can still receive a hold

- **Role:** D1
- **Preconditions:** D1 has no affiliated patients.
- **Steps:** Open Calendar.
- **Expected behavior:** The patient dropdown is empty, and the page explains that a patient can still hold a seat.
- **Validation:**
  - V1. The note says patients the doctor is already connected with appear in the list, and that anyone can still hold an open seat, which shows up above.
  - V2. Send request stays disabled because no patient is chosen.

## 5. Patient holds a seat

### CB-PAT-01 Hold an open seat with a reason

- **Role:** P1, doctor D1
- **Steps:** Select a future Open seat. Enter "Lab review". Choose Hold this seat.
- **Expected behavior:** The seat is reserved for P1 and waits for D1. Appointments does not gain a row.
- **Validation:**
  - V1. The success text is "Seat held for {day and time}. {D1 name} has been asked to confirm. Nobody else can take it while it is held." The day and time use the form `Tue Nov 24, 9:00 AM`.
  - V2. The seat label is Held for P1 and shows P1's name. With a photo on file, the round photo is shown.
  - V3. P1's notice is under "Waiting on the other person" and reads "Waiting for {D1 name} to confirm {time}."
  - V4. The notice and the seat offer Cancel. They do not offer Confirm.
  - V5. P1's Appointments list has no new row.
  - V6. The dashboard upcoming visits do not include this hold.
  - V7. D1's Doctors list for P1 is unchanged by the hold alone.

### CB-PAT-02 Hold an open seat with no reason

- **Role:** P1
- **Steps:** Select a future Open seat. Leave the reason empty. Hold it.
- **Expected behavior:** The hold succeeds. The reason is optional.
- **Validation:**
  - V1. The same hold success message appears.
  - V2. The seat is Held.
  - V3. No purpose line is shown on the seat.

### CB-PAT-03 Never mind closes the panel and does not hold

- **Role:** P1
- **Steps:** Select an Open seat. Type a reason. Choose Never mind.
- **Expected behavior:** The panel closes and the seat stays Open.
- **Validation:**
  - V1. The boarding panel is gone.
  - V2. The seat still reads Open.
  - V3. Appointments is unchanged.
  - V4. Opening that seat again starts with an empty reason.

### CB-PAT-04 Reason cannot exceed 200 characters

- **Role:** P1
- **Steps:** Select an Open seat. Enter 200 characters and hold. Repeat with 201 characters if the field allows it.
- **Expected behavior:** 200 characters is accepted. Anything longer is refused.
- **Validation:**
  - V1. The reason field stops input at 200 characters.
  - V2. A 200-character reason holds the seat.
  - V3. A longer reason, if submitted, shows "Keep the reason under 200 characters." and leaves the seat Open.

### CB-PAT-05 The patient can cancel their own hold

- **Role:** P1
- **Preconditions:** CB-PAT-01 hold is waiting on D1.
- **Steps:** Choose Cancel on the notice, or open the seat and choose Cancel.
- **Expected behavior:** The reservation ends. The time is Open. Appointments never received a row.
- **Validation:**
  - V1. The success text is "The seat is open again."
  - V2. The seat reads Open and can be held again.
  - V3. P1's waiting notice is gone.
  - V4. D1's "Needs your answer" notice for that seat is gone.
  - V5. Appointments still has no row for that time.

### CB-PAT-06 A second patient cannot take or open the held seat

- **Role:** P3, while P1 holds a seat with D1
- **Steps:** Open D1's calendar. Find the held time. Try to select it.
- **Expected behavior:** P3 sees that the time is taken, without P1's identity, and cannot open it.
- **Validation:**
  - V1. The label is Held.
  - V2. P1's name and photo are not shown.
  - V3. The button is disabled.
  - V4. P3 has no notice for P1's hold.

### CB-PAT-07 Two patients cannot save the same open seat

- **Role:** P1 and P3
- **Steps:** Both select the same future Open seat. Both choose Hold this seat as close together as possible.
- **Expected behavior:** One hold is saved. The other is told the seat was taken.
- **Validation:**
  - V1. One patient sees the hold success message.
  - V2. The other sees "That seat was just taken. Pick another open one."
  - V3. Only one seat row exists for that doctor and start time.
  - V4. Only the successful patient's Appointments list stays empty of a new visit. Neither patient gets an appointment from the race.

## 6. Doctor offers, closes, and reopens

### CB-DOC-01 Send a request to a connected patient

- **Role:** D1, patient P1
- **Preconditions:** P1 is affiliated with D1.
- **Steps:** Choose P1. Select a future Open seat. Enter "Follow-up". Choose Send request.
- **Expected behavior:** The seat waits for P1. P1's Appointments list does not gain a row yet.
- **Validation:**
  - V1. The success text is "Request sent to {P1 name} for {time}. The seat stays held until they accept."
  - V2. D1 sees P1's name on the seat, and P1's photo when a picture is on file.
  - V3. D1's notice is under "Waiting on the other person" and reads "Waiting for {P1 name} to accept {time}."
  - V4. P1's notice is under "Needs your answer" and reads "{D1 name} offered {time}. Accept to add it to your appointments."
  - V5. P1's Appointments list has no new row.
  - V6. The dashboard upcoming list does not include it.

### CB-DOC-02 Send request stays off until a patient is chosen

- **Role:** D1
- **Steps:** Leave the patient dropdown on "Choose a patient". Select an Open seat.
- **Expected behavior:** The doctor can read the seat, and cannot send it.
- **Validation:**
  - V1. The panel says "Choose a patient above before you send this seat."
  - V2. Send request is disabled.
  - V3. Close seat is still available.
  - V4. No seat row is created by opening the panel.

### CB-DOC-03 A doctor cannot offer a seat to a patient they are not connected with

- **Role:** D1
- **Preconditions:** P2 is not on D1's affiliated list.
- **Steps:** Confirm P2 is absent from the dropdown. If a request is forced for P2's id, record the result.
- **Expected behavior:** The offer is refused.
- **Validation:**
  - V1. P2 is not in the Patient dropdown.
  - V2. A forced offer returns "Choose a patient you are already connected with."
  - V3. No seat is held and P2's Appointments list is unchanged.

### CB-DOC-04 Close an open seat

- **Role:** D1
- **Steps:** Select a future Open seat. Choose Close seat.
- **Expected behavior:** Patients cannot select that time. Appointments is unchanged.
- **Validation:**
  - V1. The success text is "Closed {time}. Patients cannot select it."
  - V2. The seat reads Closed.
  - V3. As P1, that button is disabled and shows Closed.
  - V4. P1's Appointments list is unchanged.
  - V5. No text is sent for the close.

### CB-DOC-05 Reopen a closed seat

- **Role:** D1
- **Preconditions:** CB-DOC-04 left a seat Closed.
- **Steps:** Open the closed seat. Choose Open this seat.
- **Expected behavior:** The time is Open for patients again.
- **Validation:**
  - V1. The success text is "That seat is open."
  - V2. The closed-seat row is gone.
  - V3. P1 can select it and sees Hold this seat.
  - V4. Appointments is unchanged.
  - V5. Keep it closed leaves the seat Closed.

### CB-DOC-06 A patient cannot close or reopen a seat

- **Role:** P1
- **Steps:** Select an Open seat. On a seat D1 closed, try to open it.
- **Expected behavior:** Close and reopen belong to the doctor.
- **Validation:**
  - V1. The patient panel has Hold this seat and Never mind. It has no Close seat control.
  - V2. A closed seat is disabled for P1.
  - V3. A forced close returns "Only the doctor can close a seat."

### CB-DOC-07 The doctor can cancel an offer before the patient accepts

- **Role:** D1
- **Preconditions:** CB-DOC-01 offer is waiting on P1.
- **Steps:** Choose Cancel on the notice or on the seat.
- **Expected behavior:** The seat opens. P1 has nothing to accept. Appointments was never written.
- **Validation:**
  - V1. The success text is "The seat is open again."
  - V2. P1's "Needs your answer" notice is gone.
  - V3. The time reads Open.
  - V4. P1's Appointments list has no row for that offer.

### CB-DOC-08 Never mind and Keep it leave the current state in place

- **Role:** D1
- **Steps:** On an Open seat, choose Never mind. On an offer D1 just sent, open it and choose Keep it.
- **Expected behavior:** Never mind only closes the panel. Keep it leaves the hold waiting.
- **Validation:**
  - V1. After Never mind, the seat is still Open and no notice exists.
  - V2. After Keep it, the offer is still Held and still waiting on the patient.

## 7. Both sides confirm

### CB-LCK-01 The doctor confirms a patient's hold

- **Role:** D1, after P1 held a seat with reason "Lab review"
- **Steps:** As D1, choose Confirm on the notice, or open the seat and choose Confirm and lock.
- **Expected behavior:** The seat locks and one Scheduled visit appears on P1's Appointments list.
- **Validation:**
  - V1. D1's success text is "You both confirmed {time}. The seat is locked, and the visit is on the patient's appointment list."
  - V2. The seat reads Booked and shows P1's name.
  - V3. D1's notice moves to "Locked in" and reads "{P1 name} is booked {time}." The actions are Cancel, with no Confirm.
  - V4. P1 sees the seat as Booked with P1's own name and photo.
  - V5. P1's locked notice reads "You are booked with {D1 name} {time}." and includes an Appointments link plus Cancel.
  - V6. Exactly one new appointment exists for P1. Compare it to section 8.

### CB-LCK-02 The patient accepts a doctor's offer

- **Role:** P1, after D1 sent a request with reason "Follow-up"
- **Steps:** As P1, choose Confirm on the notice, or open the seat and choose Confirm and lock.
- **Expected behavior:** The same lock occurs. The visit is on P1's Appointments list.
- **Validation:**
  - V1. P1's success text is "You both confirmed {time}. The visit is on your Appointments list."
  - V2. The seat is Booked.
  - V3. Exactly one Scheduled appointment exists for P1 at that start.
  - V4. D1 sees the locked notice "{P1 name} is booked {time}."

### CB-LCK-03 The person who is waiting cannot confirm early

- **Role:** P1 while waiting on D1, then D1 while waiting on P1
- **Steps:** On a patient hold, try to confirm as P1. On a doctor offer, try to confirm as D1.
- **Expected behavior:** Only the person who has not confirmed yet can confirm.
- **Validation:**
  - V1. The waiting person's panel offers Cancel, not Confirm and lock.
  - V2. A forced confirm by the patient on their own hold returns "Waiting on the doctor to confirm."
  - V3. A forced confirm by the doctor on their own offer returns "Waiting on the patient to accept."
  - V4. The seat stays Held and no appointment is created.

### CB-LCK-04 Confirm is refused when the time was filled underneath the hold

- **Role:** D1
- **Preconditions:** P1 holds 9:00. Before D1 confirms, add a non-cancelled appointment for another patient with D1 at 9:00, or give P1 a different non-cancelled appointment that overlaps 9:00.
- **Steps:** D1 chooses Confirm.
- **Expected behavior:** The confirm fails, the hold is removed, and no calendar appointment is written for the hold.
- **Validation:**
  - V1. The message is "That time is already booked." or "There is already an appointment at this time." matching which overlap was created.
  - V2. The held seat row is gone and the time is no longer Held.
  - V3. No appointment with notes "Booked on the calendar after both sides confirmed." was added by this confirm.

### CB-LCK-05 Someone else cannot confirm, cancel, or release the seat

- **Role:** P3 or D2
- **Preconditions:** A hold or a locked seat exists between P1 and D1.
- **Steps:** Call the confirm, cancel, or release action with the other account.
- **Expected behavior:** The action is rejected. The seat and any appointment stay as they were.
- **Validation:**
  - V1. Confirm or cancel of a request returns "This request belongs to someone else."
  - V2. Release of a locked seat returns "This seat belongs to someone else."
  - V3. P1's appointment status is unchanged.

## 8. Appointment written at lock

Use the visit created by CB-LCK-01 or CB-LCK-02.

### CB-APT-01 Field values when a reason was entered

- **Role:** P1
- **Steps:** Open Appointments. Find the new row. Open Update.
- **Expected behavior:** The row is a normal Scheduled visit filled from the seat and the doctor.
- **Validation:**
  - V1. Status is Scheduled.
  - V2. Title is the reason, cut at 120 characters.
  - V3. Purpose is the full reason, up to 200 characters.
  - V4. With whom is D1's display name, cut at 120 characters.
  - V5. Location is D1's clinic address, cut at 160 characters.
  - V6. Starts at the seat start. Ends 30 minutes later.
  - V7. Notes is "Booked on the calendar after both sides confirmed."
  - V8. The row belongs to P1, not to D1.

### CB-APT-02 Field values when no reason was entered

- **Role:** P1
- **Preconditions:** Lock a seat that was held with an empty reason. D1 has no clinic address.
- **Steps:** Open the new appointment.
- **Expected behavior:** Empty reason and empty clinic use the fallback text.
- **Validation:**
  - V1. Title is "Office visit".
  - V2. Purpose is empty.
  - V3. Location is "Clinic".
  - V4. Status is Scheduled and the notes line is the booked-on-calendar sentence.

### CB-APT-03 The visit appears on the list, the day, and the dashboard

- **Role:** P1
- **Steps:** Open Appointments. Sort by When. Filter by the visit title, by D1's name, and by Scheduled. Open the dashboard for that date.
- **Expected behavior:** The locked visit behaves like any appointment the patient typed in.
- **Validation:**
  - V1. The list shows the start, "until" the end time, the title, the purpose, the location, with whom, and a Scheduled pill.
  - V2. Search by title, purpose, or location finds it. Search by provider name finds it. Status Scheduled keeps it. Status Cancelled hides it.
  - V3. Update opens `/appointments/edit/{id}`.
  - V4. The dashboard upcoming list includes it while the start is still in the future and the status is Scheduled.
  - V5. The dashboard day list for that date shows the visit and the status actions.

### CB-APT-04 The doctor's name is added to the patient's doctor list

- **Role:** P1
- **Preconditions:** P1's doctor list did not already contain D1's display name.
- **Steps:** Lock a seat. Open Doctors.
- **Expected behavior:** The lock discovers the doctor from the new appointment.
- **Validation:**
  - V1. A doctor row exists with D1's display name.
  - V2. Its source is from an appointment.
  - V3. Locking a second visit with the same name does not create a duplicate row.

### CB-APT-05 The Appointments link on a locked notice opens the list

- **Role:** P1
- **Steps:** On the locked notice, choose Appointments.
- **Expected behavior:** The patient lands on the appointment list that contains the booked visit.
- **Validation:**
  - V1. The address is `/appointments`.
  - V2. The booked visit is visible.
  - V3. D1's locked notice has Cancel and does not show that Appointments link.

## 9. One request at a time, and overlapping time

### CB-RUL-01 A second hold with the same doctor is refused while one request is open

- **Role:** P1 and D1
- **Preconditions:** One Held seat already exists between them.
- **Steps:** Hold or send a different future seat for the same pair.
- **Expected behavior:** The second request is blocked until the first is answered or cancelled.
- **Validation:**
  - V1. The message is "There is already an open request between you. Answer it or withdraw it before holding another seat."
  - V2. The first seat stays Held.
  - V3. The second time stays Open.
  - V4. After the first request is cancelled or locked, a new hold on a different open time succeeds.

### CB-RUL-02 The patient cannot hold two seats at the same time, even with two doctors

- **Role:** P1
- **Preconditions:** P1 has a Held or Booked seat with D1 at 9:00.
- **Steps:** Select D2 and hold D2's 9:00 seat. Then hold D2's 9:30 seat.
- **Expected behavior:** Overlap is refused. A later seat is allowed.
- **Validation:**
  - V1. The 9:00 attempt returns "There is already a seat at this time."
  - V2. D2's 9:00 stays Open.
  - V3. D2's 9:30 hold succeeds when 9:00–9:30 does not overlap another seat.

### CB-RUL-03 The patient's own appointment blocks a new hold

- **Role:** P1
- **Preconditions:** P1 has a Scheduled appointment at 10:00–10:30 with any provider.
- **Steps:** Hold D1's 10:00 seat. Cancel that appointment on Appointments. Hold 10:00 again.
- **Expected behavior:** A non-cancelled appointment blocks the time. A cancelled one does not.
- **Validation:**
  - V1. The first hold returns "There is already an appointment at this time."
  - V2. No seat row is created.
  - V3. After the appointment status is Cancelled, the 10:00 hold succeeds.
  - V4. A Completed or Missed appointment at that time also blocks the hold.

### CB-RUL-04 An existing visit with the doctor blocks the seat for everyone

- **Role:** P1
- **Preconditions:** Some patient has a non-cancelled appointment whose with-whom name matches D1, overlapping 11:00. It was entered on Appointments or Set Appointment, not on Calendar.
- **Steps:** Open D1's 11:00 seat as P1 and as D1.
- **Expected behavior:** The map shows the time as Booked. A new hold is refused.
- **Validation:**
  - V1. P1 sees Taken, with no other patient's name or photo, and the button is disabled.
  - V2. D1 sees the patient's name. The photo shows only when D1 has an active chart grant for that patient, or the booking itself came from a calendar seat.
  - V3. A hold or offer at that time returns "That time is already booked."
  - V4. A Cancelled appointment with the same name and time does not block the seat.

### CB-RUL-05 Doctor name matching ignores title and credentials

- **Role:** P1
- **Preconditions:** D1's display name is "Morgan Chen". An appointment with whom "Dr. Morgan Chen, MD" overlaps a seat.
- **Steps:** Open that seat on D1's calendar.
- **Expected behavior:** The names are treated as the same doctor.
- **Validation:**
  - V1. The seat shows Booked or Taken, not Open.
  - V2. The same match applies to "Dr", "Doctor", and a trailing MD, DO, NP, PA, RN, RD, PhD, FNP, or PAC.
  - V3. Punctuation in the name does not leave the seat Open.

### CB-RUL-06 A closed seat cannot be held

- **Role:** P1
- **Preconditions:** D1 closed the seat.
- **Steps:** Try to hold it.
- **Expected behavior:** The patient cannot select it. A forced hold is refused.
- **Validation:**
  - V1. The button is disabled and reads Closed.
  - V2. A forced hold returns "The doctor closed that seat."
  - V3. Appointments is unchanged.

### CB-RUL-07 Off-grid times are refused

- **Role:** P1 or D1
- **Steps:** Force a hold for Saturday 9:00, for Wednesday 9:15, for Wednesday 7:30, and for Wednesday 5:00 PM.
- **Expected behavior:** Only the painted weekday seats can be booked.
- **Validation:**
  - V1. Saturday or Sunday returns "The calendar is open Monday through Friday."
  - V2. A time outside 8:00–4:30, or a minute other than :00 or :30, returns "Choose one of the open seats."
  - V3. A start that is already in the past returns "That seat is in the past."
  - V4. No appointment is created.

## 10. Cancel a booked visit

### CB-CAN-01 The patient cancels a locked visit from Calendar

- **Role:** P1
- **Preconditions:** A future locked seat from CB-LCK-01.
- **Steps:** Open the booked seat. Read the note. Choose Cancel appointment. Then open Appointments.
- **Expected behavior:** The visit stays on the list as Cancelled, and the seat opens.
- **Validation:**
  - V1. The panel says "Cancel this visit and the seat opens for everyone."
  - V2. The success text is "The appointment is cancelled and the seat is open again."
  - V3. The seat reads Open and another patient can hold it.
  - V4. The appointment row remains. Status is Cancelled.
  - V5. Notes ends with "Cancelled from the calendar." The earlier booked-on-calendar sentence is still there.
  - V6. The visit leaves the dashboard upcoming list.
  - V7. It is not shown as Missed.
  - V8. Keep it closes the panel and leaves the visit Scheduled.

### CB-CAN-02 The doctor cancels the same kind of visit

- **Role:** D1
- **Preconditions:** A future locked seat for P1.
- **Steps:** Choose Cancel on the locked notice, or Cancel appointment on the seat.
- **Expected behavior:** P1's visit is Cancelled and the seat opens.
- **Validation:**
  - V1. The success text matches CB-CAN-01.
  - V2. P1's appointment status is Cancelled and the notes gain "Cancelled from the calendar."
  - V3. P1's locked notice is gone.
  - V4. The seat is Open on both calendars.

### CB-CAN-03 Cancel from Calendar is refused when the visit is no longer Scheduled

- **Role:** P1
- **Preconditions:** The locked visit was marked Completed, or Missed, while its start is still in the future, so the seat is still on the map.
- **Steps:** Open the booked seat and choose Cancel appointment.
- **Expected behavior:** The cancel does not reopen the seat.
- **Validation:**
  - V1. The message is "This visit is no longer scheduled, so the seat stays on the calendar."
  - V2. The seat remains Booked.
  - V3. The appointment status stays Completed or Missed.
  - V4. Notes do not gain a second cancel sentence.

### CB-CAN-04 A past booked seat cannot be cancelled from the map

- **Role:** P1
- **Preconditions:** A locked seat whose start time has passed.
- **Steps:** Try to open that seat. If a cancel is forced, record it.
- **Expected behavior:** The past seat cannot be selected, and a forced cancel is refused.
- **Validation:**
  - V1. The button is disabled.
  - V2. A forced cancel of the appointment returns "That time has already passed."
  - V3. The appointment is not set to Cancelled by that attempt.

### CB-CAN-05 A visit entered on Appointments can be cancelled from the map

- **Role:** P1 and D1
- **Preconditions:** P1 has a future Scheduled appointment typed on Appointments. With whom matches D1. There is no seat row.
- **Steps:** As P1, open that Booked time and choose Cancel appointment. Repeat a fresh appointment as D1.
- **Expected behavior:** The appointment becomes Cancelled and the time opens, even though Calendar did not create it.
- **Validation:**
  - V1. The success text is "The appointment is cancelled and the seat is open again."
  - V2. Status is Cancelled and notes gain "Cancelled from the calendar."
  - V3. The time reads Open.
  - V4. A doctor whose display name does not match with-whom receives "This appointment belongs to someone else." and the visit stays Scheduled.

## 11. What Appointments does back to the seat

Start each scenario from a future locked visit unless it says otherwise.

### CB-BACK-01 Editing details at the same start leaves the seat booked

- **Role:** P1
- **Steps:** Update the title, purpose, location, with whom, and notes. Keep the start minute and status Scheduled. Save.
- **Expected behavior:** The appointment saves. The calendar seat stays locked.
- **Validation:**
  - V1. Appointments shows the edited title, purpose, location, and with whom.
  - V2. The seat is still Booked for the original half hour.
  - V3. The seat still shows the original calendar reason until the seat row is removed.
  - V4. The doctor list still contains the original doctor name from the lock.

### CB-BACK-02 Moving the start time opens the old seat

- **Role:** P1
- **Steps:** Change Starts to a different minute on a future weekday. Save. Open Calendar.
- **Expected behavior:** The old half hour is released. The visit remains on Appointments at the new time.
- **Validation:**
  - V1. The old seat row is gone and that time reads Open, unless another visit still covers it.
  - V2. The appointment row still exists with the new start.
  - V3. If the new time overlaps D1 and with-whom still matches D1, D1's map shows that new time as Booked through the appointment, not through the old seat.
  - V4. Status is unchanged.

### CB-BACK-03 Cancelling on the appointment edit page opens the seat

- **Role:** P1
- **Steps:** Open Update. Set status to Cancelled. Save.
- **Expected behavior:** The list shows Cancelled and the calendar time opens.
- **Validation:**
  - V1. Status is Cancelled.
  - V2. The seat row is gone.
  - V3. The time reads Open for P1 and for another patient.
  - V4. Notes are whatever the patient saved. This path does not append "Cancelled from the calendar."

### CB-BACK-04 Cancel on the dashboard day list opens the seat

- **Role:** P1
- **Steps:** On the dashboard, open the visit's date and choose Cancel.
- **Expected behavior:** The status change releases the seat.
- **Validation:**
  - V1. The day list shows Cancelled.
  - V2. The visit leaves upcoming visits.
  - V3. The calendar seat is gone and the time is Open.

### CB-BACK-05 Completed or Missed at the same minute keeps the seat

- **Role:** P1
- **Steps:** Set the future visit to Completed and save. Book a second visit and set that one to Missed at the same start minute.
- **Expected behavior:** Those statuses stay on the appointment. The seat stays because the start minute did not change and the status is not Cancelled.
- **Validation:**
  - V1. Appointments shows Completed or Missed.
  - V2. The original half hour is still Booked.
  - V3. Cancel appointment on that seat returns "This visit is no longer scheduled, so the seat stays on the calendar."
  - V4. Upcoming visits omit it, because upcoming visits are Scheduled only.

### CB-BACK-06 Deleting the appointment opens the seat

- **Role:** P1
- **Steps:** Open Update and choose Delete.
- **Expected behavior:** The visit is removed from Appointments and the seat is removed from Calendar.
- **Validation:**
  - V1. The list no longer contains the visit.
  - V2. The seat row is gone.
  - V3. The time reads Open.
  - V4. Dashboard upcoming and the day list no longer show it.

### CB-BACK-07 A past Scheduled visit becomes Missed without opening the seat

- **Role:** P1
- **Preconditions:** A locked visit whose end time is already in the past, still stored as Scheduled.
- **Steps:** Open Appointments, or open the dashboard.
- **Expected behavior:** The list marks it Missed. The old seat row remains, and the time is not selectable.
- **Validation:**
  - V1. Status is Missed after the page loads.
  - V2. The row uses the missed-row styling.
  - V3. The seat row still exists.
  - V4. The map shows that time as past and disabled.
  - V5. It counts in this month's missed visits when its start is in the current month.
  - V6. It does not count as an upcoming visit.

## 12. Hold lifetime

### CB-EXP-01 An unanswered hold drops after 48 hours

- **Role:** P1 and D1
- **Preconditions:** A Held seat whose last update is older than 48 hours, and whose start is still in the future.
- **Steps:** Open Calendar as P1 and as D1.
- **Expected behavior:** The hold is removed. The time is Open. No appointment was created.
- **Validation:**
  - V1. The seat reads Open.
  - V2. Both notices for that request are gone.
  - V3. Appointments has no row from that hold.
  - V4. No "request was cancelled" text is sent for the expiry.
  - V5. Either person can use the seat again.

### CB-EXP-02 An unanswered hold drops when its start time arrives

- **Role:** P1
- **Preconditions:** A Held seat whose start is now or earlier, even if it is younger than 48 hours.
- **Steps:** Open Calendar.
- **Expected behavior:** The pending seat is removed and the time shows as Past.
- **Validation:**
  - V1. The hold notice is gone.
  - V2. The time is disabled and reads Past.
  - V3. No appointment was created.

### CB-EXP-03 A booked seat does not expire at 48 hours

- **Role:** P1
- **Preconditions:** A locked seat confirmed more than 48 hours ago, with the visit still in the future.
- **Steps:** Open Calendar and Appointments.
- **Expected behavior:** The booking remains.
- **Validation:**
  - V1. The seat is Booked.
  - V2. The locked notice is still present.
  - V3. The appointment is still Scheduled.

### CB-EXP-04 Locked notices hide visits that have already started

- **Role:** P1
- **Preconditions:** More than one locked future visit, plus one locked visit that has started.
- **Steps:** Read the notice list.
- **Expected behavior:** Only future locked seats are listed, soonest first, up to 20.
- **Validation:**
  - V1. The started visit is absent from "Locked in".
  - V2. The remaining locked notices are ordered by start time.
  - V3. At most 20 notices are shown.
  - V4. Pending holds are included even when a later locked visit would exceed the cap, because the cap is applied after the pending rows and the future locked rows are ordered together by start time. Confirm the 20 soonest of that combined set.

## 13. Texts

For each text scenario, repeat once with consent and a phone, and once without. The success sentence gains " A text was sent too." only when the text is actually sent.

| Action | Recipient | Body |
| --- | --- | --- |
| Patient holds a seat | Doctor | Medical Manager: a patient wants to book a time on your calendar. Open Calendar to confirm or decline. |
| Doctor sends a request | Patient | Medical Manager: a doctor offered you a visit time. Open Calendar to accept or decline. |
| Both confirm | The other person | Medical Manager: a visit time is confirmed. Open Calendar to see it. |
| Either person cancels a request | The other person | Medical Manager: a visit request was cancelled and that time is open again. |
| Either person cancels a booked visit | The other person | Medical Manager: a confirmed visit was cancelled and that time is open again. |

### CB-SMS-01 A consented phone receives the matching text

- **Role:** P1 and D1, both with phone and SMS consent
- **Steps:** Run each row in the table above.
- **Expected behavior:** The other person is texted, and the on-screen success message says a text was sent.
- **Validation:**
  - V1. Each action's success message ends with "A text was sent too."
  - V2. The body matches the table row exactly.
  - V3. The actor is not the recipient. The patient hold texts the doctor. The doctor offer texts the patient. Confirm, cancel request, and cancel visit text the other party.
  - V4. Closing a seat, reopening a seat, Never mind, and Keep it send no text.

### CB-SMS-02 No phone or no consent skips the text and still saves the seat

- **Role:** P2, or D1 with consent removed
- **Steps:** Hold, offer, confirm, and cancel once for an account with no phone, and once for an account whose consent is not granted.
- **Expected behavior:** The calendar action succeeds. No text is sent. The success message does not claim that a text was sent.
- **Validation:**
  - V1. The seat or appointment change matches the action.
  - V2. The success message does not contain "A text was sent too."
  - V3. No outbound text is recorded for that account.

## 14. Live board

### CB-LIV-01 The other open calendar updates without a manual reload

- **Role:** P1 and D1, two browsers, same doctor calendar
- **Steps:** With both calendars open, hold a seat, confirm it, then cancel the visit.
- **Expected behavior:** The other browser updates from the live notice. A quiet browser also updates on its own poll.
- **Validation:**
  - V1. Within a few seconds of the save, the other browser shows Held, then Booked, then Open.
  - V2. Notices on the other browser move through Waiting, Needs your answer, Locked in, and then disappear, matching the action.
  - V3. A browser left untouched updates within about 8 seconds.
  - V4. Leaving the page stops that browser from applying later updates.

### CB-LIV-02 A patient watching a different doctor does not see this doctor's seats change

- **Role:** P3 viewing D2, while P1 and D1 change a seat
- **Steps:** Hold and lock a seat on D1. Watch P3's screen.
- **Expected behavior:** D2's map is unchanged.
- **Validation:**
  - V1. P3's seats and notices do not show P1's hold.
  - V2. Opening D1's calendar as P3 then shows the held or booked seat, with identity hidden as in CB-PAT-06.

## 15. Privacy and photos

### CB-PRV-01 Identity is limited to the two people on the seat

- **Role:** P1, P3, and D1
- **Preconditions:** A Held seat and a Booked seat for P1 with D1. P1 has a photo.
- **Steps:** View both seats as each person.
- **Expected behavior:** P1 and D1 see P1. Everyone else sees only Held or Taken.
- **Validation:**
  - V1. P1 sees P1's initials or photo, and P1's name, on both seats.
  - V2. D1 sees the same name. The photo is present because the seat came from Calendar.
  - V3. P3 sees Held or Taken, with no name, initials, or photo.
  - V4. The accessible name for P3 does not include P1's name.

### CB-PRV-02 A shared seat lets the doctor load the patient's photo

- **Role:** D1
- **Preconditions:** P1 has a photo. A non-closed seat exists between them. D1 has no chart grant.
- **Steps:** Open the photo address for P1 while signed in as D1. Cancel or let the seat expire. Open the photo address again.
- **Expected behavior:** The photo is available while they share a seat, and blocked after they do not.
- **Validation:**
  - V1. During the hold or booking, the photo request returns the image.
  - V2. After the seat is gone, and with no active grant, the photo request is forbidden.
  - V3. P1 can always load P1's own photo.
  - V4. A closed seat does not count as a shared seat.

### CB-PRV-03 Another patient cannot load the photo from the calendar

- **Role:** P3
- **Steps:** Request P1's profile photo while P1 has a seat with D1.
- **Expected behavior:** P3 is refused.
- **Validation:**
  - V1. The photo request is forbidden.
  - V2. The calendar seat does not display the image.

## 16. Reminders after the visit exists

Reminders use the appointment row. They do not run for a hold.

### CB-REM-01 A hold does not call or text a reminder

- **Role:** P1
- **Preconditions:** A Held seat inside the next 24 hours. Reminder processing runs.
- **Steps:** Wait for a reminder cycle.
- **Expected behavior:** No appointment reminder is sent, because no Scheduled visit exists.
- **Validation:**
  - V1. No reminder row is stored for that hold.
  - V2. P1 receives no visit reminder call for that time.

### CB-REM-02 A locked Scheduled visit is called on the usual windows

- **Role:** P1
- **Preconditions:** The locked visit is Scheduled. Reminders are enabled. A phone is saved.
- **Steps:** Run the reminder cycle while the start is 24 hours to 2 hours away. Run it again while the start is 1 hour to 8 minutes away.
- **Expected behavior:** One call in each window. The call names the patient, the purpose or title, the doctor, and the place.
- **Validation:**
  - V1. The day-before window sends one call and does not send a second call inside that same window.
  - V2. The hour-before window sends one call.
  - V3. The spoken visit reason is the purpose when purpose is filled, otherwise the title.
  - V4. The doctor name and location from the appointment are included.
  - V5. A home address produces a travel sentence when a drive estimate is available.

### CB-REM-03 Cancelling or completing the visit stops later calls

- **Role:** P1
- **Steps:** Cancel the visit from Calendar, or mark it Completed, before the reminder window. Run the cycle.
- **Expected behavior:** A visit that is not Scheduled is not called.
- **Validation:**
  - V1. No new reminder call is sent.
  - V2. A visit moved to a new start can be called for the new time.
  - V3. The old start is not called again after the time changes.

### CB-REM-04 Reminders stay off when the patient turned them off or has no phone

- **Role:** P2, or P1 with appointment reminders disabled
- **Preconditions:** A Scheduled locked visit inside a reminder window.
- **Steps:** Run the reminder cycle.
- **Expected behavior:** The cycle skips that patient.
- **Validation:**
  - V1. No call is placed.
  - V2. The appointment stays Scheduled.

## 17. Set Appointment beside Calendar

Set Appointment writes the patient's list immediately. It does not hold a seat and does not wait for the patient.

### CB-SET-01 A granted patient gets a visit at once

- **Role:** D1
- **Preconditions:** P1 has approved access for D1.
- **Steps:** Open Set Appointment. Choose P1. Enter a future date, 09:00, and reason "Virtual check-in". Save.
- **Expected behavior:** P1 sees the visit on Appointments immediately.
- **Validation:**
  - V1. The page says the visit appears on the patient's appointment list, and it points to Calendar for a seat that waits until the patient accepts.
  - V2. The success text says it was saved and that P1 will see it on their appointment list.
  - V3. Status is Scheduled. Title and purpose are "Virtual check-in".
  - V4. With whom is D1. Location is "Virtual visit". Ends 30 minutes after the start.
  - V5. Notes say the visit was set by D1 during a virtual visit.
  - V6. No Held seat notice is created.

### CB-SET-02 That visit occupies the doctor's calendar

- **Role:** P3 and D1
- **Preconditions:** CB-SET-01 saved a visit on a calendar seat time, and D1's name matches with-whom.
- **Steps:** Open that time on Calendar as D1 and as P3.
- **Expected behavior:** The time shows Booked. A calendar hold at that time is refused.
- **Validation:**
  - V1. P3 sees Taken and cannot select it.
  - V2. D1 can open it and can cancel it with Cancel appointment.
  - V3. A patient hold returns "That time is already booked."

### CB-SET-03 Set Appointment refuses a missing grant, a blank reason, and a past time

- **Role:** D1
- **Steps:** Save for a patient with no grant. Save with a blank reason for P1. Save for a time more than a minute in the past.
- **Expected behavior:** Nothing is written.
- **Validation:**
  - V1. No grant returns "This patient has not approved that access."
  - V2. A blank reason returns "Reason is required."
  - V3. A reason over 200 characters returns "Reason is too long."
  - V4. A past time returns "Choose a current or future date and time."
  - V5. P1's Appointments list is unchanged after each refusal.
  - V6. The empty-patient state on the page says "No patient has approved access for an appointment."

### CB-SET-04 A patient cannot open Set Appointment

- **Role:** P1
- **Steps:** Open `/set-appointment`.
- **Expected behavior:** The patient is not given the doctor form.
- **Validation:**
  - V1. The save form is not available to P1.
  - V2. P1's Appointments list gains no row from this attempt.

## 18. Notices and panel copy

### CB-NOT-01 Notice lanes and buttons match the seat state

- **Role:** P1 and D1
- **Steps:** Create one patient hold, one doctor offer, and one locked future visit. Read both notice lists.
- **Expected behavior:** Each request is in one lane, with the actions from the table.
- **Validation:**
  - V1. Needs your answer shows Confirm and Cancel.
  - V2. Waiting on the other person shows Cancel only.
  - V3. Locked in shows Cancel. The patient also sees Appointments.
  - V4. Lane order is Needs your answer, then Waiting, then Locked in.
  - V5. The purpose shows under the summary when a reason was saved.
  - V6. Confirm on the notice and Confirm and lock on the seat produce the same lock and the same appointment.
  - V7. Cancel on the notice and Cancel on the seat produce the same open seat.

### CB-NOT-02 The selected-seat panel names the state

- **Role:** P1 and D1
- **Steps:** Select an Open seat, a Held seat, a Booked seat, and, as D1, a Closed seat.
- **Expected behavior:** The panel eyebrow and actions match the state.
- **Validation:**
  - V1. Open shows "Open seat", the time range, and the doctor name.
  - V2. Held shows "Held seat". The waiting person sees Cancel and Keep it. The other person sees Confirm and lock and Cancel.
  - V3. Booked shows "Booked seat" and, when the viewer is a party and the time is in the future, Cancel appointment and Keep it.
  - V4. Closed shows "Closed seat", Open this seat, and Keep it closed, for the doctor only.
  - V5. A reason already saved is visible on Held, Booked, and Closed. The Open panel shows the reason input instead.

## 19. Failure messages that must stay exact

Use this list when a scenario reaches an error. The alert is the danger style. A success alert is the success style. A failed save that throws shows "That could not be saved. Try again."

| Condition | Exact message |
| --- | --- |
| Doctor account tries to hold as a patient | Only a patient account can hold a seat. |
| Patient account tries to offer as a doctor | Only a doctor account can offer a seat. |
| Offer without a patient | Choose a patient. |
| Offer to someone not affiliated | Choose a patient you are already connected with. |
| Weekend | The calendar is open Monday through Friday. |
| Time is not a painted seat | Choose one of the open seats. |
| Start is now or earlier | That seat is in the past. |
| Reason over 200 characters | Keep the reason under 200 characters. |
| Same seat saved by someone else | That seat was just taken. Pick another open one. |
| Seat already occupied on close | That seat is already held or booked. |
| Doctor already has a visit then | That time is already booked. |
| Patient already has a visit then | There is already an appointment at this time. |
| Patient already has a seat then | There is already a seat at this time. |
| Pair already has a pending request | There is already an open request between you. Answer it or withdraw it before holding another seat. |
| Closed seat | The doctor closed that seat. |
| Confirm a request that disappeared | That request is no longer waiting. |
| Release when the visit is not Scheduled | This visit is no longer scheduled, so the seat stays on the calendar. |
| Cancel a visit that already started | That time has already passed. |
| Action on another person's visit | This appointment belongs to someone else. |
| Unexpected save error | That could not be saved. Try again. |

### CB-MSG-01 Success and failure are visibly different

- **Role:** P1
- **Steps:** Hold a seat. Then hold a time the rules refuse.
- **Expected behavior:** The first result uses the success alert. The second uses the danger alert. The refused action does not clear a booking that was not saved.
- **Validation:**
  - V1. The hold message is in the success alert.
  - V2. The refusal is in the danger alert and matches the table.
  - V3. After a success, the selected-seat panel closes.
  - V4. After a refusal, the seat the person tried to take is unchanged.
  - V5. Buttons disable while the save is in progress, so a double click does not create two seats.
