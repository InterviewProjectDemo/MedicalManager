# Calendar schedule

The Calendar at `/calendar` is a live seat map for one doctor. A patient holds an open seat, or a doctor offers one to a patient they already know. The seat stays reserved until the other person answers. It becomes a visit on the patient's Appointments list only after both have confirmed.

A hold is not an appointment. Nothing is added, changed, or removed on Appointments until the seat locks, or until someone cancels a visit that is already booked.

The page is limited to Patient and Doctor accounts. Any other signed-in account sees: "The calendar is for patient and doctor accounts."

## Seat map

Open time is the absence of a row. Each doctor's week is Monday through Friday. Each day runs from 8:00 AM to 4:30 PM in 30-minute seats (the last seat starts at 4:30 and ends at 5:00). Weekends and any other minute are rejected.

The board opens on the current week. If Friday 4:30 has already passed and the address has no `week` value, it opens on the next week. Previous week stops eight weeks back. Next week stops sixteen weeks ahead. The address keeps `week` as `yyyy-MM-dd`. A patient also keeps `doctor`. A doctor keeps `patientUserId` when that query was used to preselect a patient.

| What you see | What it means | Who can open it |
| --- | --- | --- |
| Open | No hold and no visit covers that half hour | Patient or doctor |
| Held | One side has confirmed. The other has not | The patient and the doctor on that hold |
| Booked | Both confirmed, or a visit already occupies the time | The patient on that visit, and the doctor |
| Closed | The doctor took the seat off the map | The doctor, to open it again |
| Past | The start time is now or earlier | Nobody |

A held seat is reserved, the way a seat on a plane is reserved, until the other person answers or 48 hours pass. A hold also drops when its start time arrives still unanswered. The seat then shows as Open again. A booked seat does not expire this way.

The board refreshes when a seat is held, locked, closed, or released, and it also reloads about every 8 seconds.

Other patients only see that a seat is Held or Taken. The patient on the seat sees their own photo and name. The doctor sees the patient's name. The photo is shown when a picture is on file and the hold came from the calendar, or when the doctor has an active chart grant for that patient. A shared seat (any status except Closed) also lets the doctor load that patient's profile photo.

## Notices

Pending and future booked seats for the signed-in person are listed above the map, up to 20, soonest first.

| Lane | Patient sees | Doctor sees | Actions |
| --- | --- | --- | --- |
| Needs your answer | The doctor offered a time. Accept to add it to Appointments | The patient asked for a time. Confirm to lock the seat | Confirm, or Cancel |
| Waiting on the other person | Waiting for the doctor to confirm | Waiting for the patient to accept | Cancel |
| Locked in | Booked with that doctor. A link opens Appointments | That patient is booked | Cancel |

Confirm and Cancel on a notice do the same work as the same buttons on the selected seat.

## What a patient can do

Patients reach Calendar from the side nav, from Appointments (**Book a seat**), and from the pictorial home ("Hold an open seat with a doctor").

1. **Find a doctor.** The search matches name, specialty, or clinic. Doctors with an active chart grant are listed first and tagged **Your doctor**. Any doctor account can be selected. A grant is not required to hold a seat. The first doctor is selected automatically.
2. **Hold this seat.** Optional reason, up to 200 characters (for example "Follow-up, lab review, check-in"). The patient is already confirmed. The seat is Held and waiting on the doctor. No appointment is created.
3. **Confirm and lock.** Used when the doctor offered the seat. Both sides are then confirmed, the seat becomes Booked, and the visit is written to Appointments.
4. **Cancel** a hold the patient started, or an offer the patient does not want. The seat row is deleted. The time is Open. No appointment exists, so Appointments does not change.
5. **Cancel appointment** on a booked seat. The visit is set to Cancelled and the seat opens again.

A patient can have only one unanswered request with a given doctor. They answer it or cancel it before holding another seat with that doctor. They also cannot hold a time that overlaps another seat of theirs, or a non-cancelled appointment already on their list.

## What a doctor can do

Doctors reach Calendar from their own nav item and from the pictorial home ("Offer a seat, or confirm a request"). The board is always the signed-in doctor's calendar. A doctor cannot open another doctor's map.

1. **Choose a patient.** The list is patients already connected with this doctor: the doctor's name is on that patient's doctor list, an existing appointment names this doctor, or a medication names this doctor as prescriber. Someone who is not on that list can still hold an open seat. That request shows up under **Needs your answer**. The doctor cannot send them a seat until they are connected.
2. **Send request.** Optional reason, same 200-character limit. The doctor is already confirmed. The seat is Held until the patient accepts. No appointment is created. The button stays disabled until a patient is chosen.
3. **Close seat.** An open seat becomes Closed. Patients cannot select it. This does not touch Appointments.
4. **Open this seat.** Removes a Closed row. The time is Open again. Appointments are unchanged.
5. **Confirm and lock.** Used when the patient held the seat. The visit is written to that patient's Appointments list.
6. **Cancel** a request that is still waiting. The seat opens. Appointments are unchanged.
7. **Cancel appointment** on a booked seat. The patient's visit is set to Cancelled and the seat opens again.

## Rules checked before a hold or a confirm

Each doctor's seats are taken one at a time, so two people cannot book the same open seat. If the save still collides, the message is "That seat was just taken. Pick another open one."

A hold or a confirm is refused when:

- The time is not an open weekday seat, or it is already in the past.
- The reason is longer than 200 characters.
- That exact start is already held, booked, or closed.
- This patient and this doctor already have an unanswered request.
- The patient already has a seat that overlaps this half hour.
- The doctor already has a non-cancelled appointment whose "with whom" name matches the doctor and whose time overlaps this half hour.
- The patient already has a non-cancelled appointment that overlaps this half hour.

If those checks fail at confirm time, the waiting seat is removed and the time opens again. The confirm does not create an appointment.

Name matching ignores "Dr", credentials such as MD or DO, and punctuation, so "Dr. Morgan Chen, MD" and "Morgan Chen" are the same person.

## Texts sent from the calendar

A text is sent only when the other person has a phone on their profile and has granted SMS consent for that number. The success message then adds "A text was sent too."

| Action | Who is texted | Message |
| --- | --- | --- |
| Patient holds a seat | Doctor | A patient wants to book a time. Open Calendar to confirm or decline. |
| Doctor sends a request | Patient | A doctor offered a visit time. Open Calendar to accept or decline. |
| Both confirm | The other person | A visit time is confirmed. Open Calendar to see it. |
| Either person cancels a request | The other person | A visit request was cancelled and that time is open again. |
| Either person cancels a booked visit | The other person | A confirmed visit was cancelled and that time is open again. |

Closing or reopening a seat does not send a text.

## What lock writes on the patient's appointment

Both confirmations create one `Appointment` for the patient and store its id on the seat. The seat status becomes Locked. The doctor's display name is added to the patient's Doctors list, source "from appointment," if that name is not already there.

| Appointment field | Value taken from the seat |
| --- | --- |
| Patient | The patient on the seat |
| Title | The reason, cut to 120 characters, or **Office visit** when no reason was entered |
| With whom | The doctor's display name |
| Location | The doctor's clinic address, cut to 160 characters, or **Clinic** |
| Purpose | The reason, or empty |
| Starts / ends | The seat start and the seat start plus 30 minutes |
| Status | Scheduled |
| Notes | "Booked on the calendar after both sides confirmed." |

The patient is told the visit is on their Appointments list. The doctor is told the seat is locked and the visit is on the patient's appointment list.

## How each calendar action hits Appointments

| Calendar action | Appointment list | Dashboard | Reminders |
| --- | --- | --- | --- |
| Hold a seat, or send a request | No row is added | Upcoming visits do not change | None. Reminders run only for Scheduled visits |
| Cancel a request | No change | No change | None |
| Close or reopen a seat | No change | No change | None |
| Both confirm | A Scheduled row appears. It can be sorted and filtered with every other visit. **Update** opens the same edit form | It appears in upcoming visits while status is Scheduled and the start is still in the future. It appears on that calendar day | The visit is eligible for the usual reminder calls |
| Cancel a booked visit from the calendar | Status becomes Cancelled. The row stays. Notes gain "Cancelled from the calendar." | It leaves upcoming visits. It is not counted as missed | Calls stop, because only Scheduled visits are called |

Cancelling from the calendar is refused when the visit is no longer Scheduled. The seat stays Booked and the message is "This visit is no longer scheduled, so the seat stays on the calendar." A visit whose start time has already passed cannot be cancelled from the map.

A booked time that came from an appointment with no seat row (typed on Appointments, or saved from Set Appointment) can still be cancelled from the map by the patient, or by the doctor whose name matches "with whom." That sets the same Cancelled status and the same note, and removes a seat if one is linked.

## How the appointment module hits the calendar

Appointments remains the patient's record of the visit. Doctors do not get the Appointments nav item, and that page does not open a patient's chart for a doctor. The patient adds, updates, and deletes rows at `/appointments` and `/appointments/edit`. The dashboard day list can also change status.

Once a calendar booking exists, later edits flow back to the seat:

| Change on the appointment | Seat on the calendar |
| --- | --- |
| Save with the same start minute, and status still Scheduled, Completed, or Missed | The booked seat stays |
| Save with a different start minute | The seat is removed. That half hour opens. The edited visit remains on Appointments and, if it still overlaps the doctor, shows as Taken through the appointment itself |
| Status set to Cancelled, including **Cancel** on the dashboard day list | The seat is removed and the time opens. The appointment row remains Cancelled |
| Status set to Completed or Missed at the same start minute | The booked seat stays. The visit shows the new status on Appointments |
| Delete | The appointment row is removed and the seat is removed. The time opens |

Changing title, purpose, location, with whom, or notes, while keeping the same start minute and a non-cancelled status, does not free the seat. The map keeps showing the original reason until the seat is gone. After the seat is gone, the map reads the appointment's purpose, or its title if purpose is empty.

If the visit end (or the start, when no end is stored) is in the past and the status is still Scheduled, opening Appointments or the dashboard marks it Missed. That automatic change does not free the seat. The half hour is already in the past, so nobody can select it.

Reminder calls use the appointment row, not the seat:

- From 24 hours before until 2 hours before, one call.
- From 1 hour before until 8 minutes before, a second call.
- The call uses the patient's name, the purpose (or the title), who the visit is with, the location, and drive time when a home address is on the profile.
- Calls are skipped when appointment reminders are off, or when no phone is saved.
- Moving the start time starts a new reminder for the new time. Cancelling or completing the visit stops further calls.

## Set Appointment is a different path

**Set Appointment** (`/set-appointment`, doctors only) writes an appointment immediately for a patient who has approved access. It does not hold a seat and does not wait for the patient to confirm. Location is "Virtual visit." Notes say the doctor set it during a virtual visit. The patient sees it on Appointments at once.

That saved visit still occupies the doctor's calendar wherever the time overlaps a seat and the provider name matches. Patients see it as Taken. Use Calendar when the time should stay reserved until the patient accepts.
