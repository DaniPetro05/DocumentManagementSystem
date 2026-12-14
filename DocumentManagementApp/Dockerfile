FROM node:alpine

WORKDIR /usr/src/app
COPY package*.json ./

RUN npm install -g @angular/cli

RUN npm install
RUN npm install bootstrap bootstrap-icons
RUN npm install @ng-bootstrap/ng-bootstrap@18.x.x

COPY . /usr/src/app

CMD ["ng", "serve", "--host", "0.0.0.0"]
