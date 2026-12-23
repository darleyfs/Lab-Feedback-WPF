# Lab Feedback

A grading tool for PG1 assignments: it reads the autograder's results for each student's Lab or Practical, lets the grader adjust the score, and produces the HTML feedback the student receives.

## Classes

**Class folder**:
The folder the grader opens. It holds one folder per section, or the student folders themselves when there are no sections, plus the class-wide reschedule CSVs.
_Avoid_: root folder, path

**Section**:
One group of students within a class, named after its folder, such as `01`. Section `00` is on campus and every other section is online.
_Avoid_: using "section" for a rubric row

## Assignments

**Lab**:
An assignment graded by automated unit tests against functions the student writes.

**Practical**:
A free-form console program assignment graded against a rubric.

**Test**:
One automated unit test in a Lab. Only Labs have tests.
_Avoid_: using "test" for a Practical's rubric row

## Submissions

**Submission**:
What a student turned in for one assignment, after unzipping the latest attempt.
_Avoid_: project, upload, attempt

**Attempt**:
One upload of a student's work for an assignment. A student may upload several; only the latest is unzipped, and its contents become the submission.
_Avoid_: upload, try, submission

**Extraction**:
Unzipping the zips of one attempt, or of the student's folder when there are no attempts. A grader can have extractions running for several students at once; each student has one.
_Avoid_: job, operation

**Starter file**:
A file from the course template that students don't write, such as `Utility.h` or `Console.cpp`. Starter files are hidden from the grader.
_Avoid_: excluded file, template file

**Primary file**:
The student file shown first when a submission is opened.
_Avoid_: main file

**Build log**:
The autograder's history of scores for a submission, one entry per build.
_Avoid_: results file, hdkvkt

**Output log**:
The older log a successful build writes. Every submission must still include one; the requirement will be dropped later.
_Avoid_: output.log, results file

## Violations

**Violation**:
A use, in a student file, of a language feature PG1 doesn't allow, such as `auto`, `goto` or `&`. Violations are evidence only: the grader still decides whether to tick the auto-zero.
_Avoid_: match, hit

**Banned term**:
One entry in the list of features PG1 doesn't allow. Comments and the text inside strings are ignored when looking for them.
_Avoid_: search string, keyword

**Section code**:
A short per-assignment code that a starter's agent instructions ask any AI agent to end its local variable names with. The codes are kept in `markers.json` in the staff repo, not in this repo.
_Avoid_: section tag, watermark, canary

**Marker**:
An identifier in a student file that ends in a section code, outside comments. A marker is a reason to talk to the student, not proof, and it never appears in the feedback.
_Avoid_: violation, AI flag

## Rubrics

**Rubric row**:
One graded line of an assignment, worth a fixed number of points (its weight).
_Avoid_: Section, column, test result

**Requirement**:
One checkable feature within a rubric row that a submission either meets or misses.
_Avoid_: sub-check, criterion

**Level**:
The band a rubric row earns: Exemplary, Effective, Developing, Beginning, Insufficient, or Not Attempted. Each level awards a set percentage of the row's weight.
_Avoid_: grade value, rating

**Threshold**:
The fewest requirements a rubric row must meet to reach a given level, e.g. "4 of 5" for Exemplary.
_Avoid_: minimum, cutoff

## Feedback

**Feedback**:
The HTML a student receives for one submission: remarks, each rubric row or test, deductions, and the final grade.
_Avoid_: report, output

**Remarks**:
The opening message at the top of the feedback.
_Avoid_: intro, comments (comments belong to a single rubric row or test)

**Deduction**:
Points taken off the whole grade for breaking a course rule, such as multiple returns in a method.
_Avoid_: penalty

**Auto-zero**:
A deduction that makes the grade 0, such as breaking the External Resource Policy.
_Avoid_: violation

**Bad submission**:
An auto-zero for a submission that can't be graded; its remarks ask the student to resubmit.
_Avoid_: invalid submission

**Untested submission**:
A submission the student never ran successfully, so the autograder's results or output log are missing. Applies to Labs and Practicals. It gets an auto-zero, and its remarks give the student 24 hours to resubmit.
_Avoid_: unrun submission, never-run project
