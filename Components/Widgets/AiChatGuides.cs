namespace MedicalManager.Components.Widgets;

/// <summary>
/// Spoken walkthroughs for the chatbot. Each step is one beat of the voice
/// and one picture of the real navigation or form.
/// </summary>
public static class AiChatGuides
{
    public const int MaxSpeech = 1400;

    public sealed record Field(string Label, string Value, bool On);

    public sealed record Step(string Kind, string Label, string Cue, string Title, string Target, Field[] Fields);

    public sealed record Topic(string Id, string Title, string Narration, string Image, string[] Keywords, Step[] Steps);

    public sealed record Tile(string Label, string Hint, string TopicId);

    public static readonly Tile[] HomeTiles =
    [
        new("Blood pressure", "See the trend, or add today's reading", "blood-pressure"),
        new("Blood sugar", "Log a glucose check", "sugar"),
        new("Labs", "Open results from the lab", "labs"),
        new("Medications", "See what you take, and when", "medication"),
        new("Appointments", "Look at a visit, or add one", "appointments"),
        new("To do", "Finish what is still open", "todos"),
        new("Calendar", "Hold an open seat with a doctor", "calendar"),
        new("Doctors", "The people who care for you", "doctors"),
        new("Med check", "Look up a medicine", "med-check")
    ];

    public static readonly Tile[] MenuTiles =
    [
        new("Say Call", "Speak with the guide", "voice"),
        new("Monitor", "Camera for family", "monitor"),
        new("Accessibility", "Easier reading and taps", "accessories"),
        new("Controls", "Arrange your logos", "controls"),
        new("Layout", "Choose home widgets", "layout"),
        new("Profile", "You, your devices, family", "profile"),
        new("Schedule", "Today's medicines", "schedule"),
        new("Resource", "Trusted health links", "resource")
    ];

    public static readonly Topic[] Topics = Build();

    private static Topic[] Build()
    {
        var meds = Fields(
            ("Name", "Lisinopril"),
            ("Dosage", "10 mg"),
            ("Frequency", "Once a day"),
            ("Purpose", "Blood pressure"),
            ("Prescribed by", "Dr. Patel"),
            ("Start date", "Today"),
            ("Currently taking", "Yes"),
            ("Days", "Every day"),
            ("Daily administer time", "Morning, 8:00"),
            ("Notes", "Take with water"));

        var pressure = Fields(
            ("Systolic", "128"),
            ("Diastolic", "78"),
            ("Pulse", "72"),
            ("Recorded at", "Now"),
            ("Notes", "After breakfast"));

        var sugar = Fields(
            ("Value (mg/dL)", "110"),
            ("Type", "Fasting"),
            ("Recorded at", "Now"),
            ("Notes", "Before breakfast"));

        var labs = Fields(
            ("Collection date", "Today"),
            ("Notes", "Fasting panel"),
            ("Glucose", "96"),
            ("HbA1c", ""),
            ("Hemoglobin", "13.4"));

        var todo = Fields(
            ("Description", "Refill lisinopril"),
            ("Priority", "High"),
            ("Finish by", "Friday 5:00"),
            ("Notes", "Call the pharmacy"));

        var profile = Fields(
            ("Full name", "Your name"),
            ("Phone", "555-0100"),
            ("Sex", "Female"),
            ("Date of birth", "Your birthday"),
            ("Home address", "123 Main Street"),
            ("Notes", "Optional"));

        var family = Fields(
            ("Name", "Alex"),
            ("Phone", "555-0199"));

        var doctor = Fields(
            ("Name", "Dr. Patel"),
            ("Specialty", "Cardiology"),
            ("Phone", "555-0100"));

        return
        [
            Guide("around", "How to find a feature", "/studio/studio-home.jpg",
                ["where", "find a feature", "home screen", "what can i do", "features"],
                Home("Home", "The home screen is a row of pictures. Click the picture for what you want to do. Blood pressure, blood sugar, labs, medications, appointments, to do, the calendar, doctors, and med check are all here.", ""),
                Menu("Menu", "The left menu opens Say Call, Monitor, Accessibility, Controls, Layout, Profile, Schedule, and Resource. Emergency is there when you need help. Account and Log out sit at the bottom.", ""),
                Done("Next", "Choose a How to topic, and I will open that window and walk through each field with you. You can tap any step to move.", "Pick a How to topic")),

            Guide("medication", "How to enter a medication", "/studio/studio-meds.jpg",
                ["medication", "medications", "medicine", "medicines", "pill", "pills", "dosage", "meds"],
                Home("Home", "On the home screen, click the Medications picture. That opens the list of what you take.", "Medications"),
                Open("Add", "Choose Add medication. A window opens, and we will fill it together.", "Medications", "Add medication"),
                Form("Name", "Name is the medicine printed on the bottle. In this practice, it is Lisinopril.", "Add medication", "Name", meds),
                Form("Dosage", "Dosage is how much you take. This practice uses 10 mg.", "Add medication", "Dosage", meds),
                Form("Frequency", "Frequency is how often. This one is once a day.", "Add medication", "Frequency", meds),
                Form("Purpose", "Purpose is the reason you take it. Here, that reason is blood pressure.", "Add medication", "Purpose", meds),
                Form("Doctor", "Prescribed by is your doctor's name. This practice says Dr. Patel.", "Add medication", "Prescribed by", meds),
                Form("Start", "Start date is the first day. Currently taking stays on while you are using it.", "Add medication", "Currently taking", meds),
                Form("Days", "Days are the days of the week. Every day is selected unless you turn one off.", "Add medication", "Days", meds),
                Form("Time", "Daily administer time is Morning, Lunch, Evening, or Bedtime. This practice checks Morning and sets 8:00. The reminder uses that time.", "Add medication", "Daily administer time", meds),
                Form("Notes", "Notes is optional. Use it for anything the other fields do not say.", "Add medication", "Notes", meds),
                Done("Save", "Choose Save. The medicine is kept, and today's Schedule follows that time. Nothing on this practice screen is saved.", "Lisinopril · Morning 8:00")),

            Guide("blood-pressure", "How to enter blood pressure", "/studio/studio-bp.jpg",
                ["blood pressure", "systolic", "diastolic"],
                Home("Home", "On the home screen, click the Blood pressure picture.", "Blood pressure"),
                Open("Add", "This page shows your latest reading. Choose Add reading, and the entry window opens.", "Blood pressure", "Add reading"),
                Form("Systolic", "Systolic is the top number. This practice uses 128.", "Add reading", "Systolic", pressure),
                Form("Diastolic", "Diastolic is the bottom number. This practice uses 78.", "Add reading", "Diastolic", pressure),
                Form("Pulse", "Pulse is optional. Enter it when you have it. This practice uses 72.", "Add reading", "Pulse", pressure),
                Form("When", "Recorded at is the date and time you took it. It starts as now. You can change it.", "Add reading", "Recorded at", pressure),
                Form("Notes", "A note is optional. This practice says after breakfast.", "Add reading", "Notes", pressure),
                Done("Save", "Choose Save. Green means in range, amber means elevated, and red means high. The graph then shows whether pressure is steady, climbing, or swinging.", "128 over 78")),

            Guide("sugar", "How to enter blood sugar", "/studio/studio-sugar.jpg",
                ["blood sugar", "glucose", "sugar"],
                Home("Home", "On the home screen, click the Blood sugar picture.", "Blood sugar"),
                Open("Add", "Choose Add reading. The entry window opens.", "Blood sugar", "Add reading"),
                Form("Value", "Value is the glucose number, in milligrams per deciliter. This practice uses 110.", "Add reading", "Value (mg/dL)", sugar),
                Form("Type", "Type is Fasting, Before meal, After meal, or Random. This practice uses Fasting.", "Add reading", "Type", sugar),
                Form("When", "Recorded at is when you took it. It starts as now.", "Add reading", "Recorded at", sugar),
                Form("Notes", "A note is optional. This practice says before breakfast.", "Add reading", "Notes", sugar),
                Done("Save", "Choose Save. The day graph and the month graph then show high, low, and average.", "110 · Fasting")),

            Guide("graph", "How to use a graph", "/studio/studio-trend.jpg",
                ["graph", "graphs", "chart", "charts", "trend"],
                Home("Home", "Graphs live on Blood pressure and on Blood sugar. This walk starts at the Blood pressure picture.", "Blood pressure"),
                Open("Graph", "On that page, choose Graph. The chart opens in its own window, and you can move that window.", "Blood pressure", "Graph"),
                S("chart", "Line", "Line draws a line through the readings. Bar draws one bar for each reading. Tap either one.", "Graph", "Line"),
                S("chart", "Bar", "Bar is the other way to see the same readings. The numbers do not change.", "Graph", "Bar"),
                S("chart", "Daily", "Daily is a single day. Monthly is the whole month. Use the arrows to move to another day or month.", "Graph", "Daily"),
                S("chart", "Range", "High, low, and average sit beside the chart. A reading outside the safe range is marked so it stands out.", "Graph", "Range"),
                S("chart", "Print", "Print makes a paper copy you can take to a visit.", "Graph", "Print")),

            Guide("labs", "How to use labs", "/studio/studio-labs.jpg",
                ["lab report", "labs", "lab"],
                Home("Home", "On the home screen, click the Labs picture.", "Labs"),
                Open("Months", "Reports are grouped by the month they were collected. Green is in range. Red needs a closer look. The months along the top move between older and newer results.", "Labs", "Add report",
                    F("This month", "", true), F("Last month", "")),
                Form("Date", "Add report asks for the collection date first. Leave a test blank when it was not done.", "Add lab report", "Collection date", labs),
                Form("Notes", "Notes is optional. This practice says fasting panel.", "Add lab report", "Notes", labs),
                Form("Panel", "Panel results are the tests. This practice fills Glucose and leaves HbA1c blank, because that test was not done.", "Add lab report", "Glucose", labs),
                S("form", "Dialysis", "Dialysis is its own section on the same form. Kt/V is one of those fields. Fill only the tests you have.", "Add lab report", "Kt/V",
                    F("Hemoglobin", "13.4"), F("Kt/V", "1.4", true), F("Phosphorus", "")),
                Done("Save", "Choose Save. The report stays with the month of that collection date.", "Saved with this month")),

            Guide("schedule", "How to use today's schedule", "/studio/studio-schedule.jpg",
                ["medication schedule", "daily schedule", "today's schedule", "mark taken"],
                Menu("Menu", "In the left menu, click Schedule. That is today's medicines, at Morning, Lunch, Evening, and Bedtime.", "Schedule"),
                S("board", "Doses", "Each dose is listed under its time of day. The times come from the medicine you saved.", "Today's schedule", "",
                    F("Morning", "Lisinopril 10 mg", true), F("Lunch", "None"), F("Evening", "None"), F("Bedtime", "None")),
                Open("Taken", "When you have taken a dose, choose Taken. A small window asks you to confirm.", "Today's schedule", "Taken"),
                S("form", "Who", "Recorded by is the person who gave it or took it. Time updated starts as now.", "Confirm status update", "",
                    F("Recorded by", "You", true), F("Time updated", "Now")),
                Done("Save", "Choose Save update. The dose then shows as taken. The medicine list itself is changed under Medications, not here.", "Morning · Taken")),

            Guide("todos", "How to use the to-do list", "/studio/studio-todo.jpg",
                ["to-do", "to do", "todo", "todos"],
                Home("Home", "On the home screen, click the To do picture.", "To do"),
                Open("Add", "Choose Add to-do. The window opens for one task.", "To do", "Add to-do"),
                Form("Task", "Description is what needs to be done. This practice says refill lisinopril.", "Add to-do", "Description", todo),
                Form("Priority", "Priority is how important it is. This practice uses High.", "Add to-do", "Priority", todo),
                Form("When", "Finish by is the date and time it should be done.", "Add to-do", "Finish by", todo),
                Form("Notes", "Notes is optional. This practice says call the pharmacy.", "Add to-do", "Notes", todo),
                Done("Save", "Choose Save. The task joins the list. Overdue items stay highlighted until they are finished or the date is changed.", "Refill lisinopril")),

            Guide("calendar", "How to use the calendar", "/studio/studio-appt.jpg",
                ["calendar"],
                Home("Home", "On the home screen, click the Calendar picture. This is where you hold an open seat with a doctor.", "Calendar"),
                S("form", "Doctor", "Find a doctor by name, then look at the open seats.", "Calendar", "",
                    F("Find a doctor", "Dr. Patel", true)),
                Open("Seat", "Click an open seat. It is held for you, and it is not locked yet.", "Tuesday, 10:00", "Hold this seat"),
                S("form", "Reason", "Reason is optional. This practice says follow-up.", "Hold this seat", "",
                    F("Reason", "Follow-up", true)),
                Done("Confirm", "The seat locks when you and the doctor both confirm. It then shows on Appointments. Either of you can cancel, and that seat opens again.", "Waiting for both to confirm")),

            Guide("appointments", "How to use appointments", "/studio/studio-appt.jpg",
                ["appointment", "appointments"],
                Home("Home", "On the home screen, click the Appointments picture. These are visits already on your list.", "Appointments"),
                S("form", "Visits", "Each row shows when the visit is, and who it is with.", "Appointments", "",
                    F("Tuesday 10:00", "Dr. Patel", true), F("Friday 2:00", "Lab review")),
                Done("Calendar", "A calendar seat appears here after you and the doctor both confirm. To hold a new seat, use the Calendar picture.", "New seats start on Calendar")),

            Guide("doctors", "How to add a doctor", "/studio/studio-doctor.jpg",
                ["doctors", "add doctor", "specialty"],
                Home("Home", "On the home screen, click the Doctors picture. People from your appointments and medications already appear here.", "Doctors"),
                Open("Add", "Choose Add doctor when you want someone who is not on the list yet.", "Doctors", "Add doctor"),
                Form("Name", "Name is what you call them. This practice uses Dr. Patel.", "Add doctor", "Name", doctor),
                Form("Specialty", "Specialty is their kind of care. This practice says cardiology.", "Add doctor", "Specialty", doctor),
                Form("Phone", "Phone is how you reach the office.", "Add doctor", "Phone", doctor),
                Done("Save", "Choose Save. A name that arrived from your records stays as it is. You can still add specialty and phone.", "Dr. Patel · Cardiology")),

            Guide("med-check", "How to use Med Check", "/studio/studio-medcheck.jpg",
                ["med check", "interaction", "side effect", "side effects"],
                Home("Home", "On the home screen, click the Med check picture. This looks up a medicine against the list you already take.", "Med check"),
                Open("Check", "Choose Check medication. A window asks for the name.", "Med Check", "Check medication"),
                S("form", "Name", "Type the medicine you want to learn about. This practice uses Ibuprofen.", "Check medication", "",
                    F("Medication name", "Ibuprofen", true)),
                Done("Result", "Serious conflicts show in red, and moderate ones show in amber. Read them with your doctor. This walkthrough does not tell you what to take.", "For you and your doctor")),

            Guide("controls", "How to use controls", "/studio/studio-controls.jpg",
                ["custom controls", "controls"],
                Menu("Menu", "In the left menu, click Controls. The window opens on top of the page.", "Controls"),
                S("board", "Configure", "Configure chooses the logos, up to five. Default Size makes them the same size. Default Position lines them up. Reset clears the page.", "Controls", "",
                    F("Configure", "", true), F("Default Size", ""), F("Default Position", ""), F("Reset", "")),
                S("move", "Move", "Drag a logo to move it. Drag the corner to resize it. Each logo still does its own job.", "Your logos", "Drag the logo"),
                Done("Close", "Close the window when you are done. The layout stays as you left it.", "Layout kept")),

            Guide("accessories", "How to use accessories", "/studio/studio-accessibility.jpg",
                ["accessory", "accessories", "accessibility"],
                Menu("Menu", "In the left menu, click Accessibility. These choices make the app easier to see and easier to tap.", "Accessibility"),
                S("board", "Groups", "The groups are tabs. General Purpose applies everywhere. Dialysis Treatment, Authorization, and the others are for those jobs.", "Accessibility", "",
                    F("General Purpose", "", true), F("Dialysis Treatment", ""), F("Authorization", "")),
                S("form", "Size", "Text size is on General Purpose, with these switches. This practice sets the text to Large.", "General Purpose", "",
                    F("Text size", "Large", true), F("High contrast", "Off"), F("Reduce motion", "Off"), F("Larger targets", "Off"), F("Strong focus", "Off"), F("Underline links", "Off"), F("Comfortable spacing", "Off")),
                S("form", "Contrast", "High contrast makes text, links, and borders stronger. Larger targets makes buttons easier to tap. Turn on only what helps you.", "General Purpose", "",
                    F("Text size", "Large"), F("High contrast", "On", true), F("Larger targets", "On"), F("Comfortable spacing", "Off")),
                S("move", "Move", "Drag a button to move it. The corner mark resizes it. Default Size and Default Position line the tab up again.", "Accessibility", "Drag a button"),
                Done("Kept", "These choices stay in this browser. They are here the next time you open Medical Manager on this device.", "Saved on this device")),

            Guide("layout", "How to set up your layout", "/studio/studio-layout.jpg",
                ["layout", "dashboard studio", "widgets"],
                Menu("Menu", "In the left menu, click Layout. This is Dashboard Studio, where you choose what the home screen shows.", "Layout"),
                S("board", "Widgets", "Each widget is a switch. Turn on the ones you want. This practice turns on Blood pressure.", "Widgets", "",
                    F("Blood pressure", "On", true), F("Blood sugar", "Off"), F("Medications", "On")),
                S("board", "Width", "On the canvas, set a width so widgets can sit side by side. One half and one third share a row. You can also drag a widget.", "Layout", "",
                    F("1/3", ""), F("1/2", "", true), F("Full", "")),
                Done("Save", "Choose Save once. This layout is yours every time you sign in.", "Your home, saved")),

            Guide("voice", "How to use Voice Call", "/studio/studio-voice.jpg",
                ["voice call", "say call"],
                Menu("Menu", "In the left menu, click Say Call. That opens a guide you can speak with.", "Say Call"),
                S("note", "Mic", "Allow the microphone when the browser asks. That lets the guide hear you.", "Microphone", "Allow"),
                Done("Talk", "Then just talk. After the guide knows your voice, saying Call can open it as well.", "The guide is listening")),

            Guide("monitor", "How to use Monitor", "/studio/studio-monitor.jpg",
                ["monitor", "camera"],
                Menu("Menu", "In the left menu, click Monitor. There is also a Monitor picture on the home screen.", "Monitor"),
                S("note", "Camera", "The camera turns on so family can see you and check in.", "Monitor", "Camera on"),
                Done("Close", "The menu shows when the camera is on. Close the Monitor window when you want the camera off.", "Close to turn the camera off")),

            Guide("profile", "How to update your profile", "/studio/studio-profile.jpg",
                ["profile", "family contact"],
                Menu("Menu", "In the left menu, click Profile. This page is you: your photo, your details, this browser's devices, and your family contact.", "Profile"),
                Open("Photo", "Your photo is at the top. Choose Change photo to take a new one or pick one you already have.", "Profile", "Change photo"),
                Open("Details", "Choose Edit details for your name, phone, and address.", "Profile details", "Edit details"),
                Form("Phone", "Full name is what we call you, and phone is how we reach you.", "Profile details", "Phone", profile),
                Form("Address", "Sex is Female, Male, Intersex, or Prefer not to say. Home address also estimates the drive to an appointment. Notes is optional.", "Profile details", "Home address", profile),
                S("form", "Devices", "Microphone, speaker, and camera are the devices this browser will use.", "Devices", "",
                    F("Microphone", "This device", true), F("Speaker", "This device"), F("Camera", "This device")),
                Form("Family", "Family contact is the person the Family button calls. Enter their name and phone.", "Family contact", "Name", family),
                Done("Save", "Choose Save on each section you changed. The family button then calls that person.", "Photo, details, and family")),

            Guide("resource", "How to use Resource", "/studio/studio-resource.jpg",
                ["resource", "trusted links"],
                Menu("Menu", "In the left menu, click Resource. This page holds trusted links and a search box.", "Resource"),
                S("form", "Ask", "The box is Ask a health question. This practice types a food question. I can show you the box. I cannot answer the health question myself.", "Resource", "",
                    F("Ask a health question", "Foods and blood sugar", true)),
                Open("Search", "Choose Search. The page looks up that question.", "Resource", "Search"),
                Done("Links", "The same page keeps trusted links for diabetes, kidney health, and nutrition. This assistant explains the screen. It does not give medical advice.", "Links stay on this page"))
        ];
    }

    private static Topic Guide(string id, string title, string image, string[] keywords, params Step[] steps)
    {
        var narration = string.Join(" ", steps.Select(step => step.Cue.Trim()));
        if (narration.Length > MaxSpeech)
        {
            var cut = narration.LastIndexOf('.', MaxSpeech - 1);
            narration = cut > 200 ? narration[..(cut + 1)] : narration[..MaxSpeech];
        }

        return new Topic(id, title, narration, image, keywords, steps);
    }

    private static Step Home(string label, string cue, string target) => S("home", label, cue, "Home", target);

    private static Step Menu(string label, string cue, string target) => S("menu", label, cue, "Left menu", target);

    private static Step Open(string label, string cue, string title, string button, params Field[] chips) =>
        S("open", label, cue, title, button, chips);

    private static Step Form(string label, string cue, string title, string active, (string Label, string Value)[] fields) =>
        S("form", label, cue, title, active, Fill(active, fields));

    private static Step Done(string label, string cue, string result) =>
        S("done", label, cue, label, result);

    private static Step S(string kind, string label, string cue, string title, string target, params Field[] fields) =>
        new(kind, label, cue, title, target, fields);

    private static Field F(string label, string value = "", bool on = false) => new(label, value, on);

    private static (string Label, string Value)[] Fields(params (string Label, string Value)[] fields) => fields;

    private static Field[] Fill(string active, (string Label, string Value)[] fields)
    {
        var index = Array.FindIndex(fields, field => field.Label == active);
        if (index < 0)
            index = 0;

        return fields.Select((field, i) => new Field(field.Label, i <= index ? field.Value : "", i == index)).ToArray();
    }
}
