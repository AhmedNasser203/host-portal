-- One database per app, so each owns its schema and can later move to its own server.
CREATE DATABASE identity;
-- The portal's own database is created by the image, because POSTGRES_USER is portal: creating it again here
-- would stop the first start with an error.
CREATE DATABASE orders;
CREATE DATABASE legacy;
CREATE DATABASE leave;
CREATE DATABASE system_c;
