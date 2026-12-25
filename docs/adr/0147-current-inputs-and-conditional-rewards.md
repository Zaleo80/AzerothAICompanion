# 0147. Separate carried inputs from future rewards

Extend ADRs 0141 and 0145 for both editions. Constrain the selected and
supporting activities' required item IDs to unreserved carried items in the
captured character state. A reward is a possible future outcome. Describe
its use after acquisition in a dependency and condition or in the outlook.
Never add it to current availability. Preserve unknown costs and enforce
accepted reservations.

Check cumulative costs in step order before choosing the final answer and
again at commit, using the same ledger. A conflict identifies the step and
the missing quantity for the existing single correction. Allow a complete,
valid revision to defer infeasible work. Never replace a feasible draft with
an overcommitted one. The final validation of intent, eligibility, sources,
resources and destinations remains mandatory. No changes to triggers, retry
limits or the interpretation of character observations.
