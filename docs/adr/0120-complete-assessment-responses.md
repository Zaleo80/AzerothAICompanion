# 0120 — Complete assessment responses

An empty nextSteps field historically retained the previous checklist. Combining
that checklist with a fresh empty strategy after a turn-in could reject the
entire assessment. Full and incremental assessments now request the complete
numbered plan, including retained steps and their resource accounting. The
explicit [clear] value remains available when no supported action remains.
Other panel fields retain their existing merge rules.

Use the same captured intentions for the request and its response schema.
Constrain the revision and decision count, and exclude Respected when there
are no session wishes. Validate identity, scope, coverage, provenance and
resources locally before publication.

Keep rejected assessments in Debug, with the previous plan and pending events
intact. The Product Owner subsequently requested “Advice update failed.” in the
existing status line under the map for a known failed advice batch. Active work
takes precedence. Keep rejection details in Debug, omit navigation rejection
and retry notices, and keep the advice panel free of status messages. Preserve
uncertain-request recovery, pacing, failed-batch suppression and manual actions.
No new inference trigger, game input or automatic retry is introduced.

The player can describe a session focus even without suggested alternatives.
Opening or cancelling the editor is local. Update plan uses the existing manual
activity selection path, bound to character, session and displayed batch.
Keep the selected focus in application memory per character. Only publish
a replacement plan after a successful assessment. Preserve saved weights
and keep the recommended plan usable without an answer.

Assess every domain in StrategicOpportunities.Domains before finalizing the
itinerary. Request the recommended focus and one or two distinct alternatives,
or a concrete reason why no second direction is feasible. The comparison and
exception stay in Debug. Bind choices to their domain and active goal benefits.
Order alternatives by summed benefit times the current planning weight, counting
each goal once per domain. Keep the accepted route first. A domain can support
several goals and a goal can benefit from several domains. Ignore unknown,
inactive and excluded goal IDs and leave saved balances untouched. Never turn
alternatives into selected stops or observations. Existing saved arrays remain
readable. Chat and navigation omit the session comparison.

Return null for excluded or infeasible domains. Read exact whole-domain
exclusions of the form "Avoid <domain>." locally as well. The assessment
interprets other wording, including mixed or exclusive preferences. Choices
in the same domain can serve different subsets of its active goals. Treat
ordinary solo or group preferences separately from firm constraints, and
reconsider participation per activity as player input changes.

After a login show a plain question, up to three distinct personalized domains
with the recommendation first, and Other last. Only Other opens a text field.
Use the existing explicit assessment to map that answer to an eligible domain.
The recommendation stays local. A selection or gameplay progress hides the
menu. UI reload is not a new login. For older plans, use the accepted steps'
domain and historical links to still-active weighted objectives, never old
actions or assumed readiness. Login itself does not request advice. Skipping
the menu never delays publication, event processing or future advice.

Dismiss or a choice hides the question and its choices for the selected
character until the application restarts, including across game logins.
Dismiss leaves the companion free to plan as usual. It sends no request,
sets no session focus and writes nothing to the character profile.

The recommended choice sets focus locally. Alternatives and submitted Other
answers set focus when admitted for the existing manual request. Include it
in subsequent assessment, Chat and navigation contexts for that character.
Respect explicit questions, hard settings and the selected itinerary.
An unsuccessful assessment does not erase the player's stated focus or
authorize retries. Restart clears the focus and dismissal, with the usual
login and progress conditions still governing menu visibility. This replaces
the game-session lifetime in ADR 0118.
