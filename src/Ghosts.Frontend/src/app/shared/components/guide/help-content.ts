// Every word of the GHOSTS Guide: what each page is for, how GHOSTS works, and the glossary.
// Static on purpose: help works with no model and no network.

import { PageId } from '../../../core/services/help.service';

export interface PageHelp {
  name: string;
  /** Where the page sits in the top bar, shown above its name. */
  area: string;
  /** What the page is for, in one sentence. */
  lead: string;
  /** What to do here, in order. */
  steps: string[];
  /** What "done" looks like. */
  done?: string;
  notes?: string[];
}

export interface Concept {
  id: string;
  title: string;
  body: string[];
  /** A numbered list after the body, each point a bold lead and its explanation. */
  points?: { lead: string; body: string }[];
}

export interface Term {
  id: string;
  term: string;
  definition: string;
  /** Where in GHOSTS you meet it. */
  where: string;
}

export const PAGES: Record<PageId, PageHelp> = {
  home: {
    name: 'Home',
    area: 'Start Here',
    lead: 'This page gives a short description of GHOSTS and the state of this server.',
    steps: [
      'Read the counts of machines, groups and NPCs on this server.',
      'Read the server version under Server.',
      'Use the top bar to open a page. The tabs you see depend on your permissions.'
    ],
    notes: [
      'If the status does not load, select Retry.',
      'The Documentation link opens the GHOSTS documentation. The GitHub link opens the source code.'
    ]
  },
  objectives: {
    name: 'Objectives',
    area: 'Objectives',
    lead: 'Record what the exercise or training should achieve, and the result.',
    steps: [
      'Select New Objective. Enter a name, a type and a priority. If you have them, add a description, success criteria and a Met When condition.',
      'Select an objective to open it. Select Add Sub-objective to divide it into performance measures or tasks.',
      'Score each sub-objective T (Trained), P (Practiced) or U (Untrained).',
      'To change the status of an objective, select the status. The statuses are Draft, Active, Achieved, Partially Met and Not Met.'
    ],
    done: 'The counts at the top show how many objectives are active and how many are achieved. They also show how many sub-objectives are trained.',
    notes: [
      'Only the name is required.',
      'To filter the list, use the search box, the type filter and the status filter.',
      'The Timeline tab of a running execution lists its objectives, and shows whether each is met.'
    ]
  },
  scenarios: {
    name: 'Scenarios',
    area: 'Scenarios',
    lead: 'This page lists the scenarios in GHOSTS. They are read-only here, because you build scenarios in Mission Control.',
    steps: [
      'Use the search box to find a scenario by name or description.',
      'Select a card, or View, to read the scenario.',
      'For an older scenario that was made in GHOSTS, select Execute to create an execution. You cannot execute a draft.'
    ],
    notes: [
      'A card with the mark Mission Control came from a Chronicle record. You create and control its executions in Mission Control.',
      'Only the members of a scenario can see a card with the mark Draft.',
      'To change a scenario, use Mission Control.'
    ]
  },
  scenario: {
    name: 'Scenario',
    area: 'Scenarios',
    lead: 'This page shows one scenario: its description, timeline, parameters and technical environment.',
    steps: [
      'Read the facts under the name: author, last update, status, duration and number of events.',
      'Open Timeline to see the time and the assignee of each event. It also shows whether a workflow or a person carries out the event.',
      'Open Parameters and Technical Environment to see the sides, threat actors, user pools, network, defenses and vulnerabilities.',
      'If the page shows Execute, select it to create an execution.'
    ],
    notes: [
      'A scenario from Mission Control has no Execute button here. Each of its executions builds its own timeline from its Chronicle record.',
      'Only people who manage the scenario see the Members tab. Owners manage members. Deployers execute the scenario. Participants take part in it. Editors can see it.'
    ]
  },
  executions: {
    name: 'Executions',
    area: 'Executions',
    lead: 'This page lists every execution, with its status and controls.',
    steps: [
      'Use the search box to find an execution. Select Refresh to reload the list.',
      'Select a card, or View, to open the execution.',
      'Select Start on an execution that is Created or Paused. Select Pause or Stop on an execution that is Running.',
      'After the execution starts, select Map to open its map.'
    ],
    notes: [
      'An execution from Mission Control shows Controlled in Mission Control. You start, pause and end it there.',
      'Cancel ends an execution that is not finished. Delete is available for an execution that is Created or finished.',
      'You see the controls only if you have permission to execute the scenario.'
    ]
  },
  executionNew: {
    name: 'Create Execution',
    area: 'Executions',
    lead: 'Create one execution of a scenario that was made in GHOSTS.',
    steps: [
      'Enter an execution name. The description is optional.',
      'To start the execution immediately after you create it, keep Auto-start selected. To start it later, clear Auto-start.',
      'Select Create & Start or Create Execution.'
    ],
    done: 'GHOSTS copies the scenario’s timeline events into the execution.',
    notes: ['If the scenario has no timeline events, GHOSTS creates the execution with no timeline items.']
  },
  execution: {
    name: 'Execution',
    area: 'Executions',
    lead: 'This page shows one execution: its timeline items, events, metrics, NPCs and terrain.',
    steps: [
      'On Timeline, watch the exercise clock, the flags and the objectives. Each item shows its time, its assignee, its kind and its status.',
      'When an item waits for a person, select Complete. Then mark the item Completed, Failed or Skipped. On an item that offers choices, select Decide.',
      'If an item has an expected response, mark the response Met or Missed.',
      'On NPCs, enter a host name for each NPC and select Save. As an alternative, select Auto-bind.',
      'On Terrain, select Build terrain. GraySpace then builds the scenario’s enclave. Select Tear down to delete the enclave.'
    ],
    notes: [
      'For an execution from Mission Control, Planned events lists each planned event. It shows whether GHOSTS carries out the event by a workflow, by an NPC action, or not at all.',
      'Use Set flag and the clear button to change the execution’s flags by hand.',
      'Overview, Events and Metrics show the execution’s details, its recorded events and its metric snapshots.',
      'The buttons you see depend on your permissions for the scenario.'
    ]
  },
  executionMap: {
    name: 'Execution Map',
    area: 'Executions',
    lead: 'This page shows a map of one execution: its sites, their status and its events.',
    steps: [
      'Use Layers to show or hide connections and the GraySpace layer.',
      'Filter by status or by team. Use the search box to find a feature.',
      'Select a feature to see its category, coordinates, properties and connections.',
      'Watch the Event Feed. Use the playback controls to replay the events in order.'
    ],
    notes: [
      'The GraySpace layer shows GraySpace’s simulated internet and this execution’s enclave.',
      'Live refresh keeps the map current. Fit bounds shows every feature in the view.'
    ]
  },
  assessment: {
    name: 'Assessment',
    area: 'Assessment',
    lead: 'This page shows Grafana panels with the results of the executions.',
    steps: [
      'Read the panels under All runs.',
      'To see one execution, select it under Run. Its panels appear under This run.',
      'Select Grafana to open the dashboards in Grafana.'
    ],
    notes: ['Grafana supplies the panels. If the panels are empty, check that Grafana is running.']
  },
  machines: {
    name: 'Machines',
    area: 'Timelines',
    lead: 'This page lists every machine whose GHOSTS client checked in with this server.',
    steps: [
      'Use the search box to find a machine. Status shows what the client last reported.',
      'Open the actions of a machine and select Run Timeline. Select a saved timeline to send it to the machine.',
      'Select Send Command to run shell commands once, in order. Select the shell and enter one command on each line.',
      'Select View Activity to see what the machine reported.'
    ],
    notes: [
      'Client Timelines lists the timelines that the client reported. Request from client asks the client to send its current timelines at its next check-in. Save to library adds a timeline to Timelines.',
      'Command output arrives with the machine’s normal results reporting.',
      'View Raw JSON shows the machine’s record. Select Delete to delete the machine.'
    ]
  },
  machineGroups: {
    name: 'Machine Groups',
    area: 'Timelines',
    lead: 'This page lists named sets of machines. You can send one timeline to all the machines in a set.',
    steps: [
      'Select New Group and enter a name.',
      'Open the actions of the group and select Manage Machines. Select the machines that belong to the group, then select Save.',
      'Select Apply Timeline. Then select a saved timeline.'
    ],
    done: 'GHOSTS queues the timeline for every machine in the group. Each machine runs it at its next check-in.',
    notes: [
      'Apply Timeline is not available for a group with no machines.',
      'View Activity shows what the group’s machines reported. Rename and Delete change the group, not its machines.'
    ]
  },
  timelines: {
    name: 'Timelines',
    area: 'Timelines',
    lead: 'This page is the library of saved timelines that you can send to machines and groups.',
    steps: [
      'Select New timeline to build one.',
      'Open the actions of a timeline to select Edit, Duplicate, View JSON or Delete.',
      'To run a timeline, go to Machines or Machine Groups and select it there.'
    ],
    notes: ['Handler flow shows the timeline’s handlers in the order they run.']
  },
  timelineEditor: {
    name: 'Timeline Editor',
    area: 'Timelines',
    lead: 'Build or change one timeline: its handlers and the events in them.',
    steps: [
      'Name the timeline.',
      'Select Add handler and select a handler type, such as BrowserChrome, Word or Command.',
      'Set UTC time on and UTC time off to the hours when the handler is active. To repeat the handler, select Loop handler.',
      'Select Add event. Enter the command, its arguments and the delay before and after, in milliseconds.',
      'Select Create timeline. If you edit an existing timeline, select Save changes.'
    ],
    done: 'The timeline appears in the Timelines list. You can send it to a machine or a group.',
    notes: [
      'Import JSON loads an existing timeline definition. Preview JSON shows what GHOSTS will save.',
      'Handler arguments are JSON. Command arguments are a JSON array or a comma-separated list.',
      'Select the Cron schedule type to run a handler on a cron expression.'
    ]
  },
  npcs: {
    name: 'NPCs',
    area: 'NPCs',
    lead: 'This page lists the simulated people on this server.',
    steps: [
      'Select Generate NPCs. Enter a campaign, an enclave, a team and the number of NPCs. A scenario is optional.',
      'Use the search box to find an NPC.',
      'Select Chat to talk with or about an NPC.',
      'Open an NPC’s actions and select View Details to read its full profile.'
    ],
    notes: ['View Raw JSON shows the NPC’s record. Select Delete to delete the NPC.']
  },
  npc: {
    name: 'NPC Details',
    area: 'NPCs',
    lead: 'This page shows the full profile of one NPC.',
    steps: [
      'Use the tabs to read the profile: home, education and career, finances and travel, attributes, relationships, access and insider threat.',
      'Open Interactions to see the NPC’s connections, interactions and knowledge transfers.',
      'To change the profile, select Edit Profile. Then select Save Profile.'
    ],
    notes: ['Export Interaction Map saves the NPC’s interactions.']
  },
  activities: {
    name: 'Activities Overview',
    area: 'NPCs',
    lead: 'This page shows the last action of each NPC. It also has a form to tell NPCs what to do next.',
    steps: [
      'Read the Real-time Activity Monitor. It refreshes every 5 seconds.',
      'To direct NPCs, select a handler under Send AI Command to NPCs.',
      'Enter an NPC’s name, or random for a random selection. Set the scale and describe the action.',
      'Select Send Command.'
    ],
    notes: [
      'Reasoning and sentiment are optional.',
      'Live Network opens the NPCs and their relationships as a graph in a new tab.'
    ]
  },
  liveNetwork: {
    name: 'Live Network',
    area: 'NPCs',
    lead: 'This page shows the NPCs as a graph. Each node is an NPC. Each line is a relationship.',
    steps: [
      'Watch the graph. A node flashes and a message appears when an NPC acts.',
      'To send a command, return to Activities Overview.'
    ],
    notes: ['A thicker line shows a stronger relationship.']
  },
  social: {
    name: 'Social',
    area: 'NPCs',
    lead: 'This page shows the social graph of each NPC: who it knows, what it knows and what it believes.',
    steps: [
      'Find the card of an NPC. The card shows the NPC’s knowledge topics and preferences. It also counts the NPC’s connections and beliefs.',
      'Select View Details to see each connection, its interactions and its knowledge transfers.',
      'Select Refresh to reload the graphs.'
    ],
    notes: [
      'The graphs grow when NPCs interact. If the page shows no graphs, create NPCs and run workflows first.',
      'Export Interaction Map saves the NPC’s interactions.'
    ]
  },
  workflows: {
    name: 'Workflows',
    area: 'Workflows',
    lead: 'Run n8n workflows on a schedule. Review the catalog that GHOSTS uses to match events.',
    steps: [
      'Under Run a Workflow, select a workflow and enter a cron schedule. Select Run Workflow.',
      'Watch the Live Execution Log while scheduled workflows run. To end the schedule of a running workflow, select Stop.',
      'Under Drafted workflows waiting for approval, read each draft and select Approve or Reject.',
      'Read the Workflow catalog to see what each workflow handles, the inputs it takes and what it does.'
    ],
    notes: [
      'You can schedule only workflows that have webhook triggers.',
      'Until you approve a drafted workflow, GHOSTS does not import it into n8n and does not carry out its event.'
    ]
  },
  users: {
    name: 'Users',
    area: 'Account',
    lead: 'This page lists the users who can sign in with a GHOSTS password, and their roles.',
    steps: [
      'Under Add a user, enter a username, display name, password and roles. Select Add.',
      'Change the roles of a user in the row for that user.',
      'Select Disable to stop a user from signing in. Select Enable to let the user sign in again.',
      'Select Reset password and enter a new password for the user. The password must have at least 8 characters.'
    ],
    notes: [
      'The roles are Administrator, Content Developer, Range Operator and Integration.',
      'This page is for servers that keep their own users. Only users with permission to manage users can open it.'
    ]
  },
  login: {
    name: 'Sign In',
    area: 'Account',
    lead: 'Sign in with your GHOSTS username and password.',
    steps: ['Enter your username and password.', 'Select Sign in.'],
    notes: ['If sign-in with a GHOSTS password is off on this server, the page says so.']
  },
  noAccess: {
    name: 'No Access',
    area: 'Account',
    lead: 'Your account does not have the permission this page needs.',
    steps: ['Select Go home.', 'If you need the page, ask the person who manages GHOSTS for a role that can use it.'],
    notes: ['Your roles are listed at the top of the profile menu.']
  }
};

export const CONCEPTS: Concept[] = [
  {
    id: 'overview',
    title: 'What GHOSTS Does',
    body: [
      'GHOSTS simulates people who use computers. It has two parts. A client runs on the machine of each simulated user. This server is the central point of control.',
      'Clients do the activity in their timelines. NPCs are the simulated people. Scenarios and executions use both in an exercise.'
    ]
  },
  {
    id: 'machines',
    title: 'Machines and Clients',
    body: [
      'A machine is any device that runs the GHOSTS client. It appears on the Machines page after its client checks in.',
      'A client checks in with the server at intervals. It reports its state and asks whether an update waits for it.',
      'The server holds anything you send to a machine, such as a timeline or a command, until the next check-in of that machine.'
    ]
  },
  {
    id: 'timelines',
    title: 'Timelines and Handlers',
    body: [
      'A timeline is a list of handlers. A handler controls one kind of activity, such as a browser, Word or a shell.',
      'Each handler holds events. An event is one command with its arguments and a delay before and after.',
      'A handler is active between its UTC time on and UTC time off. A looping handler repeats its events.'
    ]
  },
  {
    id: 'groups',
    title: 'Machine Groups',
    body: [
      'A machine group is a named set of machines.',
      'When you apply a timeline to a group, GHOSTS queues it for every machine in the group. Each machine runs it at its next check-in.'
    ]
  },
  {
    id: 'npcs',
    title: 'NPCs',
    body: [
      'An NPC is a simulated person with a profile: a name, a career, relationships, access and more.',
      'You generate NPCs in batches for a campaign, an enclave and a team.',
      'When NPCs interact, GHOSTS records their connections, what they learn and what they believe. The Social page shows this.'
    ]
  },
  {
    id: 'scenarios',
    title: 'Scenarios and Executions',
    body: [
      'A scenario is the plan for an exercise. You build scenarios in Mission Control. GHOSTS shows them as read-only.',
      'An execution is one run of a scenario. You can watch every execution here.',
      'You start, pause and end an execution from Mission Control there. An execution created in GHOSTS has its controls here.'
    ]
  },
  {
    id: 'items',
    title: 'Timeline Items',
    body: ['An execution’s timeline is a list of items, one for each event GHOSTS carries out. Each item has a kind.'],
    points: [
      { lead: 'Workflow.', body: 'An n8n workflow carries out the item.' },
      { lead: 'Auto.', body: 'GHOSTS carries out the item itself, with an update to machines.' },
      { lead: 'Manual.', body: 'A person carries out the item and marks it Completed, Failed or Skipped.' }
    ]
  },
  {
    id: 'run-state',
    title: 'Clock, Flags and Decisions',
    body: [
      'Each execution has an exercise clock. The clock shows minutes from the start.',
      'A flag is a named fact about the execution, such as contained. People with permission to execute the scenario set and clear flags by hand.',
      'A decision is the choice a person made on an item that offers choices.'
    ]
  },
  {
    id: 'objectives',
    title: 'Objectives and Assessment',
    body: [
      'An objective states what the exercise should achieve. Sub-objectives divide it into performance measures or tasks. Each sub-objective has a score: Trained, Practiced or Untrained.',
      'An objective can have a Met When condition that uses flags and the clock, such as flag:contained && clock>=30. An execution shows whether each objective is met.',
      'The Assessment page shows Grafana panels for all executions, or for one execution that you select.'
    ]
  },
  {
    id: 'workflows',
    title: 'Workflows',
    body: [
      'Workflows run in n8n. GHOSTS can run a workflow on a cron schedule, or as a timeline item in an execution.',
      'The workflow catalog lists what each workflow handles. GHOSTS matches Mission Control’s NPC events against it.',
      'When no workflow in the catalog matches, a model drafts a workflow. A person must approve the draft before GHOSTS uses it.'
    ]
  },
  {
    id: 'terrain',
    title: 'Terrain and NPC Hosts',
    body: [
      'Terrain is the network that an execution uses. GraySpace builds the scenario’s enclave on a deployed base.',
      'Each NPC in an execution is bound to a host name. After a client with that host name registers, the NPC is on a registered machine.'
    ]
  },
  {
    id: 'access',
    title: 'Roles and Permissions',
    body: [
      'Your roles decide which tabs and buttons you see. The server checks every action again.',
      'A scenario also has members: owners, editors, deployers and participants. Membership decides who can execute the scenario or take part in it.'
    ]
  }
];

export const GLOSSARY: Term[] = [
  { id: 'activity', term: 'Activity', definition: 'Something a machine or an NPC did, as reported to the server.', where: 'Machines, Machine Groups, Activities Overview' },
  { id: 'assessment', term: 'Assessment', definition: 'Grafana panels that show the results of executions.', where: 'Assessment' },
  { id: 'auto-bind', term: 'Auto-bind', definition: 'A button that binds the NPCs of an execution to hosts by name, one NPC for each host.', where: 'Execution, NPCs tab' },
  { id: 'campaign', term: 'Campaign', definition: 'The top-level label given to a batch of generated NPCs.', where: 'NPCs' },
  { id: 'check-in', term: 'Check-in', definition: 'A client’s regular call to the server to report its state and collect any waiting update.', where: 'Machines, Machine Groups' },
  { id: 'chronicle-record', term: 'Chronicle record', definition: 'The record Mission Control keeps for a scenario or an execution. GHOSTS shows the record ID on each scenario and execution that came from a record.', where: 'Scenarios, Executions' },
  { id: 'client', term: 'Client', definition: 'The GHOSTS program that runs on a machine and carries out its timeline.', where: 'Machines' },
  { id: 'cron', term: 'Cron schedule', definition: 'An expression that says when something repeats, such as */15 * * * * for every 15 minutes.', where: 'Workflows, Timeline Editor' },
  { id: 'decision', term: 'Decision', definition: 'The choice a person records on a timeline item that offers choices.', where: 'Execution, Timeline tab' },
  { id: 'draft', term: 'Draft', definition: 'A scenario that is not published. Only its members see it, and you cannot execute it.', where: 'Scenarios' },
  { id: 'drafted-workflow', term: 'Drafted workflow', definition: 'A workflow that a model wrote for an NPC event that no workflow in the catalog matches. It waits for a person to approve or reject it.', where: 'Workflows' },
  { id: 'enclave', term: 'Enclave', definition: 'A named part of the exercise network. NPCs belong to one, and GraySpace builds one for an execution.', where: 'NPCs, and the Terrain tab of Execution' },
  { id: 'event', term: 'Event', definition: 'In a timeline, one command inside a handler. In a scenario, one thing that happens at a set time. In an execution, something the execution recorded.', where: 'Timeline Editor, Scenario, Execution' },
  { id: 'execution', term: 'Execution', definition: 'One run of a scenario. The Assessment page calls an execution a run.', where: 'Executions' },
  { id: 'exercise-clock', term: 'Exercise clock', definition: 'The time of one execution, shown as minutes from the start, such as T+30m.', where: 'Execution, Timeline tab' },
  { id: 'expected-response', term: 'Expected response', definition: 'What participants should do in response to an item. A person marks it Met or Missed.', where: 'Execution, Timeline tab' },
  { id: 'flag', term: 'Flag', definition: 'A named fact about an execution that is either set or not. Met When conditions can read flags.', where: 'Execution, Timeline tab' },
  { id: 'grayspace', term: 'GraySpace', definition: 'The app that builds the terrain of an execution and provides the simulated internet shown on the map.', where: 'The Terrain tab of Execution, and Execution Map' },
  { id: 'handler', term: 'Handler', definition: 'The part of a client that drives one kind of activity, such as BrowserChrome, Word, Outlook or Command.', where: 'Timeline Editor, Activities Overview' },
  { id: 'host', term: 'Host', definition: 'The host name that an NPC is bound to in an execution. It matches the machine whose client reports that name.', where: 'Execution, NPCs tab' },
  { id: 'knowledge-transfer', term: 'Knowledge transfer', definition: 'A topic one NPC gained, or lost, through a connection with another.', where: 'Social, NPC Details' },
  { id: 'machine', term: 'Machine', definition: 'A device that runs the GHOSTS client.', where: 'Machines' },
  { id: 'machine-group', term: 'Machine group', definition: 'A named set of machines. When you apply a timeline to the group, all its machines get the timeline.', where: 'Machine Groups' },
  { id: 'member', term: 'Member', definition: 'A person with a role on a scenario: Owner, Editor, Deployer or Participant.', where: 'Scenario, Members tab' },
  { id: 'met-when', term: 'Met When', definition: 'A condition that says when an objective counts as met, such as flag:contained && clock>=30.', where: 'Objectives' },
  { id: 'mission-control', term: 'Mission Control', definition: 'The app where you build scenarios, and create and control their executions.', where: 'Scenarios, Executions' },
  { id: 'n8n', term: 'n8n', definition: 'The workflow engine GHOSTS uses to run workflows.', where: 'Workflows' },
  { id: 'npc', term: 'NPC', definition: 'A non-player character: a simulated person with a profile, relationships and activity.', where: 'NPCs' },
  { id: 'npc-action', term: 'NPC action', definition: 'One way GHOSTS carries out a planned event: the execution’s NPCs do it.', where: 'Execution, Planned events tab' },
  { id: 'objective', term: 'Objective', definition: 'Something the exercise or training should achieve. Its type is MET, JMET, Rehearsal, Onboarding or Tool Training.', where: 'Objectives, and the Timeline tab of Execution' },
  { id: 'planned-event', term: 'Planned event', definition: 'An event from Mission Control’s plan for an execution. GHOSTS carries it out by a workflow or an NPC action, or leaves it to another app or a person.', where: 'Execution, Planned events tab' },
  { id: 'role', term: 'Role', definition: 'What a user can do in GHOSTS: Administrator, Content Developer, Range Operator or Integration.', where: 'Profile menu, Users' },
  { id: 'saved-timeline', term: 'Saved timeline', definition: 'A timeline kept in the library, ready to send to a machine or a group.', where: 'Timelines' },
  { id: 'scenario', term: 'Scenario', definition: 'The plan for an exercise: its events, parameters and technical environment. You build it in Mission Control.', where: 'Scenarios' },
  { id: 'score', term: 'Score', definition: 'How well a sub-objective was performed: T (Trained), P (Practiced) or U (Untrained).', where: 'Objectives' },
  { id: 'snapshot', term: 'Snapshot', definition: 'A set of metrics recorded at one moment of an execution.', where: 'Executions, and the Metrics tab of Execution' },
  { id: 'social-graph', term: 'Social graph', definition: 'An NPC’s connections, with the interactions and knowledge that passed along them.', where: 'Social, NPC Details' },
  { id: 'sub-objective', term: 'Sub-objective', definition: 'A performance measure or task under an objective.', where: 'Objectives' },
  { id: 'team', term: 'Team', definition: 'A group within an enclave that NPCs belong to. On the map, features are Blue Team, Red Team or White Cell.', where: 'NPCs, Execution Map' },
  { id: 'terrain', term: 'Terrain', definition: 'The network built for an execution: its hosts, segments and addresses.', where: 'Execution, Terrain tab' },
  { id: 'timeline', term: 'Timeline', definition: 'For a machine, the handlers and events its client carries out. For a scenario or an execution, the ordered events of the exercise.', where: 'Timelines, Scenario, Execution' },
  { id: 'timeline-item', term: 'Timeline item', definition: 'One entry in an execution’s timeline. Its kind is Workflow, Auto or Manual.', where: 'Execution, Timeline tab' },
  { id: 'white-cell', term: 'White Cell', definition: 'The people who control the exercise. They complete manual items, set flags and mark responses.', where: 'Execution, Execution Map' },
  { id: 'workflow', term: 'Workflow', definition: 'An n8n workflow GHOSTS runs on a schedule or as a timeline item.', where: 'Workflows, Execution' },
  { id: 'workflow-catalog', term: 'Workflow catalog', definition: 'The list of workflows with what each handles, the inputs it takes and what it does.', where: 'Workflows' }
];
