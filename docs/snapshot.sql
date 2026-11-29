\echo === STUDENTS
SELECT "Id", "StudentNumber", "Name", "Contact", "IsActive" AS eligible FROM "Students" ORDER BY "Id";
\echo === EQUIPMENT
SELECT "Id", "Identifier", "Name", "Description", "IsAvailable" FROM "Equipment" ORDER BY "Id";
\echo === BORROWINGS
SELECT b."Id", s."StudentNumber" AS student, e."Identifier" AS item,
       CASE b."Status" WHEN 0 THEN 'Active' ELSE 'Returned' END AS status,
       b."BorrowDate", b."ExpectedReturnDate", b."ReturnDate"
FROM "Borrowings" b
JOIN "Students" s ON s."Id" = b."StudentId"
JOIN "Equipment" e ON e."Id" = b."EquipmentId"
ORDER BY b."Id";
