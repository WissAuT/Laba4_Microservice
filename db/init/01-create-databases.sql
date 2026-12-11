-- Лабораторная №4: по одной базе данных на каждый сервис.
-- Скрипт выполняется один раз при первой инициализации контейнера PostgreSQL.
-- Роль laba4 создаётся самим образом через POSTGRES_USER=laba4.

CREATE DATABASE auth_db   OWNER laba4;
CREATE DATABASE race_db   OWNER laba4;
CREATE DATABASE betting_db OWNER laba4;
CREATE DATABASE tot_db    OWNER laba4;
CREATE DATABASE payout_db OWNER laba4;
CREATE DATABASE notif_db  OWNER laba4;
