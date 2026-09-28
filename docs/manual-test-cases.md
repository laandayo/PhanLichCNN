# Manual SQL Server test cases

Use a non-production database copy with compatible schema and procedures. The application itself does not create or alter database objects.

1. A valid schedule for an active teacher and vehicle assigned to the selected course should be `VALID`.
2. `NgayBD >= NgayKT`, missing required cells, or unparsable dates should be `ERROR`.
3. Unknown/inactive teacher, teacher not assigned to course, unknown/inactive vehicle, or vehicle not assigned to course should be `ERROR`.
4. A teacher schedule or vehicle schedule overlapping an existing active schedule should be `ERROR`.
5. Two imported rows that overlap on the same teacher should both be `ERROR`; repeat with the same vehicle and then both same.
6. Adjacent intervals such as 08:00–09:00 and 09:00–10:00 should remain `VALID`.
7. Confirm that a batch containing one invalid row cannot enable the database write button.
8. With all rows valid, canceling the confirmation must make no database changes.
9. Confirm a valid batch on the test database and verify every inserted row has `IsKhoaHocXeTap=0`, status active, database sourced teacher name, and the submitted course/vehicle/time.
10. Cause a live warning procedure to return a conflict after preview. The write should abort without retry and the outer transaction should leave no partial batch.
11. Cause an insert procedure error partway through a multi-row batch. Verify the outer transaction rolls back all rows.
